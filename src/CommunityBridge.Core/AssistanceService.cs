using CommunityBridge.Core.Data;
using Microsoft.Data.Sqlite;

namespace CommunityBridge.Core;

/// <summary>
/// All business rules: identity, permissions, request states and fund balances.
/// Knows nothing about MCP, so it can be tested directly.
/// </summary>
public sealed class AssistanceService(Database db, string? staffId, TimeProvider? clock = null)
{
    public static readonly IReadOnlyList<string> Purposes = ["Rent", "Utilities", "Transportation", "Other"];
    public static readonly IReadOnlyList<string> Statuses = ["Pending", "Approved", "Rejected", "Paid"];

    private const int MaxNotesLength = 500;
    private const int MaxReasonLength = 500;
    private const int MaxKeyLength = 100;

    private readonly TimeProvider _clock = clock ?? TimeProvider.System;

    // ---------------------------------------------------------------- reads

    public StaffView GetCurrentStaff()
    {
        var caller = ResolveCaller();
        return new StaffView(caller.StaffId, caller.StaffName, caller.Role.ToString(),
                             caller.NonprofitId, caller.NonprofitName);
    }

    public IReadOnlyList<ParticipantView> ListParticipants()
    {
        var caller = ResolveCaller();
        using var connection = db.Open();
        return Query(connection, null,
            "SELECT Id, Name FROM Participants WHERE NonprofitId = @np ORDER BY Id",
            reader => new ParticipantView(reader.GetString(0), reader.GetString(1)),
            ("@np", caller.NonprofitId));
    }

    public IReadOnlyList<FundSummary> GetFundingSummaries(string? fundId = null)
    {
        var caller = ResolveCaller();
        var fundFilter = Blank(fundId);

        using var connection = db.Open();
        if (fundFilter is not null)
        {
            return [LoadFund(connection, null, caller, fundFilter)];
        }

        return Query(connection, null, FundSelect + " WHERE NonprofitId = @np ORDER BY Id",
                     ReadFund, ("@np", caller.NonprofitId));
    }

    public RequestView GetRequest(long requestId)
    {
        var caller = ResolveCaller();
        using var connection = db.Open();
        return LoadRequest(connection, null, caller, requestId).ToView();
    }

    public IReadOnlyList<RequestView> ListRequests(string? status = null, string? fundId = null)
    {
        var caller = ResolveCaller();

        var statusFilter = Blank(status);
        if (statusFilter is not null)
        {
            statusFilter = Statuses.FirstOrDefault(s => s.Equals(statusFilter, StringComparison.OrdinalIgnoreCase))
                ?? throw new AppException(ErrorCodes.Validation,
                       $"status must be one of: {string.Join(", ", Statuses)}.");
        }

        var fundFilter = Blank(fundId);
        using var connection = db.Open();
        if (fundFilter is not null)
        {
            LoadFund(connection, null, caller, fundFilter); // an unknown fund is an error, not an empty list
        }

        return Query(connection, null,
            RequestSelect + """
                 WHERE NonprofitId = @np
                   AND (@status IS NULL OR Status = @status)
                   AND (@fund IS NULL OR FundId = @fund)
                 ORDER BY Id
                """,
            ReadRequest,
            ("@np", caller.NonprofitId), ("@status", statusFilter), ("@fund", fundFilter))
            .Select(row => row.ToView())
            .ToList();
    }

    // ---------------------------------------------------------------- create

    public CreateRequestResult CreateRequest(CreateRequestInput input)
    {
        var caller = RequireRole(Role.CaseWorker);

        // Validate the input before touching any business data.
        var participantId = RequiredText(input.ParticipantId, "participantId");
        var fundId = RequiredText(input.FundId, "fundId");
        var purpose = Purposes.FirstOrDefault(p => p.Equals(input.Purpose?.Trim(), StringComparison.OrdinalIgnoreCase))
            ?? throw new AppException(ErrorCodes.Validation, $"purpose must be one of: {string.Join(", ", Purposes)}.");
        var amountCents = Money.ParseRequestAmount(input.Amount);
        var notes = OptionalText(input.Notes, "notes", MaxNotesLength);
        var key = OptionalText(input.IdempotencyKey, "idempotencyKey", MaxKeyLength);

        using var connection = db.Open();
        // BeginTransaction() is BEGIN IMMEDIATE: it takes the write lock now, so the checks below
        // and the insert cannot be interleaved with another writer.
        using var tx = connection.BeginTransaction();

        // 1. A retry with a known key returns the original request (IDEM-02).
        if (key is not null)
        {
            var existing = Query(connection, tx,
                RequestSelect + " WHERE NonprofitId = @np AND IdempotencyKey = @key",
                ReadRequest, ("@np", caller.NonprofitId), ("@key", key)).SingleOrDefault();

            if (existing is not null)
            {
                var sameDetails = existing.ParticipantId == participantId
                                  && existing.FundId == fundId
                                  && existing.Purpose == purpose
                                  && existing.AmountCents == amountCents
                                  && existing.Notes == notes;
                return sameDetails
                    ? new CreateRequestResult(existing.ToView(), Replayed: true)
                    : throw new AppException(ErrorCodes.IdempotencyConflict,
                        "This idempotencyKey was already used for a request with different details.");
            }
        }

        // 2. The participant and fund must belong to the caller's nonprofit (SEC-03).
        var participantExists = Scalar(connection, tx,
            "SELECT 1 FROM Participants WHERE Id = @id AND NonprofitId = @np",
            ("@id", participantId), ("@np", caller.NonprofitId)) is not null;
        if (!participantExists)
        {
            throw new AppException(ErrorCodes.NotFound, $"Participant '{participantId}' was not found.");
        }

        // 3. The fund must be active (BR-04).
        if (!LoadFund(connection, tx, caller, fundId).IsActive)
        {
            throw new AppException(ErrorCodes.Validation, $"Fund '{fundId}' is not active.");
        }

        // 4. One request per participant and purpose per UTC day, whichever fund it uses (BR-05).
        var now = Now();
        var duplicateId = Scalar(connection, tx, """
            SELECT Id FROM AssistanceRequests
            WHERE NonprofitId = @np AND ParticipantId = @participant AND Purpose = @purpose
              AND substr(CreatedAt, 1, 10) = substr(@now, 1, 10)
              AND Status <> 'Rejected'
            """,
            ("@np", caller.NonprofitId), ("@participant", participantId), ("@purpose", purpose), ("@now", now));
        if (duplicateId is not null)
        {
            throw new AppException(ErrorCodes.DuplicateRequest,
                $"Participant '{participantId}' already has a {purpose} request today (request {duplicateId}).");
        }

        // The nonprofit and creator come from the caller, never from the input (SEC-04).
        Execute(connection, tx, """
            INSERT INTO AssistanceRequests
                (NonprofitId, ParticipantId, FundId, Purpose, AmountCents, Notes, Status,
                 IdempotencyKey, CreatedBy, CreatedAt)
            VALUES
                (@np, @participant, @fund, @purpose, @amount, @notes, 'Pending',
                 @key, @staff, @now)
            """,
            ("@np", caller.NonprofitId), ("@participant", participantId), ("@fund", fundId),
            ("@purpose", purpose), ("@amount", amountCents), ("@notes", notes),
            ("@key", key), ("@staff", caller.StaffId), ("@now", now));

        var newId = Convert.ToInt64(Scalar(connection, tx, "SELECT last_insert_rowid()"));
        var created = LoadRequest(connection, tx, caller, newId);

        tx.Commit();
        return new CreateRequestResult(created.ToView(), Replayed: false);
    }

    // ---------------------------------------------------------------- approve

    public DecisionResult Approve(long requestId)
    {
        var caller = RequireRole(Role.ProgramManager);

        using var connection = db.Open();
        // BEGIN IMMEDIATE takes the write lock now, so competing approvals wait their turn
        // instead of reading a balance that is about to change.
        using var tx = connection.BeginTransaction();

        var request = LoadPendingRequest(connection, tx, caller, requestId);
        if (!LoadFund(connection, tx, caller, request.FundId).IsActive)
        {
            throw new AppException(ErrorCodes.Validation, $"Fund '{request.FundId}' is not active."); // BR-04
        }

        Decide(connection, tx, caller, requestId, "Approved", reason: null);

        // Check and reserve in ONE statement: the row only changes if the money is available.
        var reserved = Execute(connection, tx, """
            UPDATE Funds
            SET CommittedCents = CommittedCents + @amount
            WHERE Id = @fund AND NonprofitId = @np
              AND AllocationCents - CommittedCents - PaidCents >= @amount
            """,
            ("@amount", request.AmountCents), ("@fund", request.FundId), ("@np", caller.NonprofitId));
        if (reserved != 1)
        {
            // Leaving without Commit() rolls back the status change above as well.
            throw new AppException(ErrorCodes.InsufficientFunds,
                "The fund does not have enough available money for this request.");
        }

        var result = LoadDecision(connection, tx, caller, request);
        tx.Commit();
        return result;
    }

    // ---------------------------------------------------------------- reject

    public DecisionResult Reject(long requestId, string reason)
    {
        var caller = RequireRole(Role.ProgramManager);
        var cleanReason = RequiredText(reason, "reason", MaxReasonLength);

        using var connection = db.Open();
        using var tx = connection.BeginTransaction();

        var request = LoadPendingRequest(connection, tx, caller, requestId);
        Decide(connection, tx, caller, requestId, "Rejected", cleanReason);

        // No fund change: a Pending request never reserved money, so there is nothing to release.
        var result = LoadDecision(connection, tx, caller, request);
        tx.Commit();
        return result;
    }

    /// <summary>Loads a request that can still be approved or rejected (BR-01).</summary>
    private static RequestRow LoadPendingRequest(SqliteConnection connection, SqliteTransaction tx, Caller caller, long requestId)
    {
        var request = LoadRequest(connection, tx, caller, requestId);
        return request.Status == "Pending"
            ? request
            : throw new AppException(ErrorCodes.InvalidTransition,
                $"Only Pending requests can be approved or rejected. Current status: {request.Status}.");
    }

    private void Decide(SqliteConnection connection, SqliteTransaction tx, Caller caller, long requestId,
                        string newStatus, string? reason)
    {
        var changed = Execute(connection, tx, """
            UPDATE AssistanceRequests
            SET Status = @status, DecidedBy = @staff, DecidedAt = @now, RejectionReason = @reason
            WHERE Id = @id AND NonprofitId = @np AND Status = 'Pending'
            """,
            ("@status", newStatus), ("@staff", caller.StaffId), ("@now", Now()), ("@reason", reason),
            ("@id", requestId), ("@np", caller.NonprofitId));
        if (changed != 1)
        {
            throw new AppException(ErrorCodes.InvalidTransition, "The request is no longer Pending.");
        }
    }

    /// <summary>The request and fund as they are now, so the caller sees the effect on the money.</summary>
    private static DecisionResult LoadDecision(SqliteConnection connection, SqliteTransaction tx, Caller caller, RequestRow request) =>
        new(LoadRequest(connection, tx, caller, request.Id).ToView(),
            LoadFund(connection, tx, caller, request.FundId));

    // ---------------------------------------------------------------- pay

    public PaymentResult RecordPayment(long requestId)
    {
        var caller = RequireRole(Role.Finance);

        using var connection = db.Open();
        using var tx = connection.BeginTransaction();

        var request = LoadRequest(connection, tx, caller, requestId);
        if (request.Status == "Paid")
        {
            throw new AppException(ErrorCodes.AlreadyPaid, "This request has already been paid.");
        }

        if (request.Status != "Approved")
        {
            throw new AppException(ErrorCodes.InvalidTransition,
                $"Only Approved requests can be paid. Current status: {request.Status}.");
        }

        // The fund may be inactive by now: money promised earlier can still be paid (BR-04).
        var statusChanged = Execute(connection, tx, """
            UPDATE AssistanceRequests SET Status = 'Paid'
            WHERE Id = @id AND NonprofitId = @np AND Status = 'Approved'
            """,
            ("@id", requestId), ("@np", caller.NonprofitId));

        // Move the amount from committed to paid. Available does not change (FR-05).
        var moved = Execute(connection, tx, """
            UPDATE Funds
            SET CommittedCents = CommittedCents - @amount,
                PaidCents      = PaidCents + @amount
            WHERE Id = @fund AND NonprofitId = @np AND CommittedCents >= @amount
            """,
            ("@amount", request.AmountCents), ("@fund", request.FundId), ("@np", caller.NonprofitId));

        if (statusChanged != 1 || moved != 1)
        {
            throw new AppException(ErrorCodes.Internal, "The payment could not be recorded consistently.");
        }

        // Payments.RequestId is UNIQUE, so a second payment row is impossible even if a check above failed.
        Execute(connection, tx, """
            INSERT INTO Payments (RequestId, NonprofitId, AmountCents, Reference, PaidBy, PaidAt)
            VALUES (@id, @np, @amount, @reference, @staff, @now)
            """,
            ("@id", requestId), ("@np", caller.NonprofitId), ("@amount", request.AmountCents),
            ("@reference", $"SIM-{requestId:D6}"), ("@staff", caller.StaffId), ("@now", Now()));

        var payment = Query(connection, tx, """
            SELECT Id, RequestId, AmountCents, Reference, PaidBy, PaidAt
            FROM Payments WHERE RequestId = @id AND NonprofitId = @np
            """,
            reader => new PaymentView(reader.GetInt64(0), reader.GetInt64(1), Money.Format(reader.GetInt64(2)),
                                      reader.GetString(3), reader.GetString(4), reader.GetString(5)),
            ("@id", requestId), ("@np", caller.NonprofitId)).Single();

        var after = LoadDecision(connection, tx, caller, request);
        tx.Commit();
        return new PaymentResult(after.Request, payment, after.Fund);
    }

    // ---------------------------------------------------------------- identity and permissions

    /// <summary>Looks up who is calling. Runs on every call; nothing from tool input is used.</summary>
    private Caller ResolveCaller()
    {
        if (string.IsNullOrWhiteSpace(staffId))
        {
            throw new AppException(ErrorCodes.Unauthenticated,
                "No staff identity is configured for this server (set CB_STAFF_ID).");
        }

        using var connection = db.Open();
        var caller = Query(connection, null, """
            SELECT s.Id, s.Name, s.NonprofitId, n.Name, s.Role
            FROM Staff s
            JOIN Nonprofits n ON n.Id = s.NonprofitId
            WHERE s.Id = @id
            """,
            reader => new Caller(reader.GetString(0), reader.GetString(1), reader.GetString(2),
                                 reader.GetString(3), Enum.Parse<Role>(reader.GetString(4))),
            ("@id", staffId.Trim())).SingleOrDefault();

        return caller ?? throw new AppException(ErrorCodes.Unauthenticated,
            "The configured staff identity is not recognised.");
    }

    private Caller RequireRole(Role role)
    {
        var caller = ResolveCaller();
        return caller.Role == role
            ? caller
            : throw new AppException(ErrorCodes.Forbidden, $"This action requires the {role} role.");
    }

    // ---------------------------------------------------------------- loading rows

    private const string RequestSelect = """
        SELECT Id, ParticipantId, FundId, Purpose, AmountCents, Notes, Status,
               CreatedBy, CreatedAt, DecidedBy, DecidedAt, RejectionReason
        FROM AssistanceRequests
        """;

    private const string FundSelect = """
        SELECT Id, Name, IsActive, AllocationCents, CommittedCents, PaidCents
        FROM Funds
        """;

    private static RequestRow LoadRequest(SqliteConnection connection, SqliteTransaction? tx, Caller caller, long requestId)
    {
        // Filtering by the caller's nonprofit makes other nonprofits' requests look like they don't exist.
        return Query(connection, tx, RequestSelect + " WHERE Id = @id AND NonprofitId = @np",
                   ReadRequest, ("@id", requestId), ("@np", caller.NonprofitId)).SingleOrDefault()
               ?? throw new AppException(ErrorCodes.NotFound, $"Request {requestId} was not found.");
    }

    private static FundSummary LoadFund(SqliteConnection connection, SqliteTransaction? tx, Caller caller, string fundId)
    {
        return Query(connection, tx, FundSelect + " WHERE Id = @id AND NonprofitId = @np",
                   ReadFund, ("@id", fundId), ("@np", caller.NonprofitId)).SingleOrDefault()
               ?? throw new AppException(ErrorCodes.NotFound, $"Fund '{fundId}' was not found.");
    }

    private static RequestRow ReadRequest(SqliteDataReader r) => new(
        r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetInt64(4),
        r.IsDBNull(5) ? null : r.GetString(5), r.GetString(6), r.GetString(7), r.GetString(8),
        r.IsDBNull(9) ? null : r.GetString(9), r.IsDBNull(10) ? null : r.GetString(10),
        r.IsDBNull(11) ? null : r.GetString(11));

    private static FundSummary ReadFund(SqliteDataReader r)
    {
        long allocation = r.GetInt64(3), committed = r.GetInt64(4), paid = r.GetInt64(5);
        return new FundSummary(r.GetString(0), r.GetString(1), r.GetInt64(2) == 1,
            Money.Format(allocation), Money.Format(committed), Money.Format(paid),
            Money.Format(allocation - committed - paid)); // BR-02
    }

    private sealed record RequestRow(
        long Id, string ParticipantId, string FundId, string Purpose, long AmountCents, string? Notes,
        string Status, string CreatedBy, string CreatedAt, string? DecidedBy, string? DecidedAt,
        string? RejectionReason)
    {
        public RequestView ToView() => new(Id, ParticipantId, FundId, Purpose, Money.Format(AmountCents),
            Status, Notes, CreatedBy, CreatedAt, DecidedBy, DecidedAt, RejectionReason);
    }

    // ---------------------------------------------------------------- helpers

    private string Now() => _clock.GetUtcNow().UtcDateTime.ToString("O");

    private static string RequiredText(string? value, string field, int maxLength = int.MaxValue)
    {
        var trimmed = Blank(value) ?? throw new AppException(ErrorCodes.Validation, $"{field} is required.");
        return trimmed.Length <= maxLength
            ? trimmed
            : throw new AppException(ErrorCodes.Validation, $"{field} must be at most {maxLength} characters.");
    }

    private static string? OptionalText(string? value, string field, int maxLength) =>
        Blank(value) is null ? null : RequiredText(value, field, maxLength);

    private static string? Blank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static SqliteCommand Command(SqliteConnection connection, SqliteTransaction? tx, string sql,
                                         (string Name, object? Value)[] parameters)
    {
        var command = connection.CreateCommand();
        command.Transaction = tx;
        command.CommandText = sql;
        foreach (var (name, value) in parameters)
        {
            // Always parameters, never string concatenation: this prevents SQL injection.
            command.Parameters.AddWithValue(name, value ?? DBNull.Value);
        }

        return command;
    }

    /// <summary>Runs a write and returns the number of rows changed.</summary>
    private static int Execute(SqliteConnection connection, SqliteTransaction? tx, string sql,
                               params (string Name, object? Value)[] parameters)
    {
        using var command = Command(connection, tx, sql, parameters);
        return command.ExecuteNonQuery();
    }

    private static object? Scalar(SqliteConnection connection, SqliteTransaction? tx, string sql,
                                  params (string Name, object? Value)[] parameters)
    {
        using var command = Command(connection, tx, sql, parameters);
        return command.ExecuteScalar();
    }

    private static List<T> Query<T>(SqliteConnection connection, SqliteTransaction? tx, string sql,
                                    Func<SqliteDataReader, T> map, params (string Name, object? Value)[] parameters)
    {
        using var command = Command(connection, tx, sql, parameters);
        using var reader = command.ExecuteReader();
        var results = new List<T>();
        while (reader.Read())
        {
            results.Add(map(reader));
        }

        return results;
    }
}

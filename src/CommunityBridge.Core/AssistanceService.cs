using CommunityBridge.Core.Data;
using Microsoft.Data.Sqlite;

namespace CommunityBridge.Core;

/// <summary>
/// All business rules: identity, permissions, request states and fund balances.
/// Knows nothing about MCP, so it can be tested directly.
/// </summary>
public sealed class AssistanceService(Database db, string? staffId)
{
    public static readonly IReadOnlyList<string> Statuses = ["Pending", "Approved", "Rejected", "Paid"];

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

    // ---------------------------------------------------------------- identity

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

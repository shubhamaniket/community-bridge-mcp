namespace CommunityBridge.Core;

public enum Role
{
    CaseWorker,
    ProgramManager,
    Finance,
}

/// <summary>The authenticated staff member, resolved on the server from the configured identity.</summary>
public sealed record Caller(string StaffId, string StaffName, string NonprofitId, string NonprofitName, Role Role);

public sealed record StaffView(string StaffId, string Name, string Role, string NonprofitId, string NonprofitName);

public sealed record ParticipantView(string Id, string Name);

public sealed record FundSummary(
    string FundId,
    string Name,
    bool IsActive,
    string Allocation,
    string Committed,
    string Paid,
    string Available);

public sealed record RequestView(
    long Id,
    string ParticipantId,
    string FundId,
    string Purpose,
    string Amount,
    string Status,
    string? Notes,
    string CreatedBy,
    string CreatedAt,
    string? DecidedBy,
    string? DecidedAt,
    string? RejectionReason);

public sealed record PaymentView(long Id, long RequestId, string Amount, string Reference, string PaidBy, string PaidAt);

public sealed record CreateRequestInput(
    string ParticipantId,
    string FundId,
    string Purpose,
    string Amount,
    string? Notes = null,
    string? IdempotencyKey = null);

public sealed record CreateRequestResult(RequestView Request, bool Replayed);

public sealed record DecisionResult(RequestView Request, FundSummary Fund);

public sealed record PaymentResult(RequestView Request, PaymentView Payment, FundSummary Fund);

namespace CommunityBridge.Core;

/// <summary>Machine-readable error codes returned to MCP clients.</summary>
public static class ErrorCodes
{
    public const string Unauthenticated = "UNAUTHENTICATED";
    public const string Forbidden = "FORBIDDEN";
    public const string NotFound = "NOT_FOUND";
    public const string Validation = "VALIDATION_ERROR";
    public const string InvalidTransition = "INVALID_TRANSITION";
    public const string InsufficientFunds = "INSUFFICIENT_FUNDS";
    public const string AlreadyPaid = "ALREADY_PAID";
    public const string DuplicateRequest = "DUPLICATE_REQUEST";
    public const string IdempotencyConflict = "IDEMPOTENCY_CONFLICT";
    public const string Internal = "INTERNAL_ERROR";
}

/// <summary>An expected business failure. Its message is safe to show to the caller.</summary>
public sealed class AppException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}

namespace MaintenX.Api.Application.Auth.Contracts;

public sealed record ConfirmEmailVerificationRequest(string Token);

public sealed record EmailVerificationRequestResult(
    bool IsSuccess,
    int StatusCode,
    string? ErrorCode = null,
    string? ErrorMessage = null,
    DateTime? ExpiresAtUtc = null)
{
    public static EmailVerificationRequestResult Success(DateTime expiresAtUtc) =>
        new(true, StatusCodes.Status202Accepted, null, null, expiresAtUtc);

    public static EmailVerificationRequestResult AlreadyVerified() =>
        new(true, StatusCodes.Status200OK);

    public static EmailVerificationRequestResult Unauthorized(string message) =>
        new(false, StatusCodes.Status401Unauthorized, "UNAUTHORIZED", message);
}

public sealed record EmailVerificationConfirmResult(
    bool IsSuccess,
    int StatusCode,
    string? ErrorCode = null,
    string? ErrorMessage = null,
    DateTime? VerifiedAtUtc = null)
{
    public static EmailVerificationConfirmResult Success(DateTime verifiedAtUtc) =>
        new(true, StatusCodes.Status200OK, null, null, verifiedAtUtc);

    public static EmailVerificationConfirmResult BadRequest(string message, string errorCode = "INVALID_VERIFICATION_TOKEN") =>
        new(false, StatusCodes.Status400BadRequest, errorCode, message);

    public static EmailVerificationConfirmResult Conflict(string message, string errorCode = "TOKEN_ALREADY_USED") =>
        new(false, StatusCodes.Status409Conflict, errorCode, message);

    public static EmailVerificationConfirmResult NotFound(string message = "Verification token not found.") =>
        new(false, StatusCodes.Status404NotFound, "NOT_FOUND", message);
}

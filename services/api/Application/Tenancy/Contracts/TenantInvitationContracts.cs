namespace MaintenX.Api.Application.Tenancy.Contracts;

using MaintenX.Api.Domain.Tenants;
using Microsoft.AspNetCore.Http;

public sealed record CreateTenantInvitationRequest(
    string InviteeEmail,
    TenantMembershipRole Role,
    int ExpiryHours = 72);

public sealed record AcceptTenantInvitationRequest(
    string Token);

public sealed record TenantInvitationResponse(
    Guid Id,
    Guid TenantId,
    string InviteeEmail,
    string InvitedRole,
    string Status,
    Guid InvitedByUserId,
    DateTime ExpiresAtUtc,
    DateTime CreatedAtUtc,
    long Version);

public sealed record CreateTenantInvitationResult(
    bool IsSuccess,
    TenantInvitationResponse? Invitation,
    string? RawToken,
    int StatusCode,
    string? ErrorCode = null,
    string? ErrorMessage = null)
{
    public static CreateTenantInvitationResult Success(TenantInvitationResponse invitation, string rawToken) =>
        new(true, invitation, rawToken, StatusCodes.Status201Created);

    public static CreateTenantInvitationResult Forbidden(string message) =>
        new(false, null, null, StatusCodes.Status403Forbidden, "FORBIDDEN", message);

    public static CreateTenantInvitationResult BadRequest(string message, string errorCode = "VALIDATION_FAILED") =>
        new(false, null, null, StatusCodes.Status400BadRequest, errorCode, message);

    public static CreateTenantInvitationResult Conflict(string message, string errorCode = "CONFLICT") =>
        new(false, null, null, StatusCodes.Status409Conflict, errorCode, message);
}

public sealed record AcceptTenantInvitationResult(
    bool IsSuccess,
    TenantMembershipResponse? Membership,
    int StatusCode,
    string? ErrorCode = null,
    string? ErrorMessage = null)
{
    public static AcceptTenantInvitationResult Success(TenantMembershipResponse membership) =>
        new(true, membership, StatusCodes.Status200OK);

    public static AcceptTenantInvitationResult BadRequest(string message, string errorCode = "INVALID_INVITATION") =>
        new(false, null, StatusCodes.Status400BadRequest, errorCode, message);

    public static AcceptTenantInvitationResult Forbidden(string message, string errorCode = "FORBIDDEN") =>
        new(false, null, StatusCodes.Status403Forbidden, errorCode, message);

    public static AcceptTenantInvitationResult NotFound(string message = "Invitation not found.") =>
        new(false, null, StatusCodes.Status404NotFound, "NOT_FOUND", message);

    public static AcceptTenantInvitationResult Conflict(string message, string errorCode = "CONFLICT") =>
        new(false, null, StatusCodes.Status409Conflict, errorCode, message);
}

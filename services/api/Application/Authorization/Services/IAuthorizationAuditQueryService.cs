namespace MaintenX.Api.Application.Authorization.Services;

using MaintenX.Api.Application.Tenancy.Contracts;
using MaintenX.Api.Domain.Auth;

/// <summary>
/// Read-only authorization audit query service for tenant-scoped and platform-scoped audit trails.
/// </summary>
public interface IAuthorizationAuditQueryService
{
    Task<TenantAuditQueryResult> GetTenantAuditEventsAsync(
        int page = 1,
        int pageSize = 25,
        CancellationToken cancellationToken = default);

    Task<PlatformAuditQueryResult> GetPlatformGrantAuditEventsAsync(
        int page = 1,
        int pageSize = 25,
        CancellationToken cancellationToken = default);
}

public sealed record TenantAuditQueryResult(
    bool IsSuccess,
    IReadOnlyList<TenantAuditEventSummary> Items,
    int TotalCount,
    int StatusCode,
    string? ErrorMessage = null)
{
    public static TenantAuditQueryResult Success(IReadOnlyList<TenantAuditEventSummary> items, int totalCount) =>
        new(true, items, totalCount, 200);

    public static TenantAuditQueryResult Forbidden(string message) =>
        new(false, [], 0, 403, message);

    public static TenantAuditQueryResult BadRequest(string message) =>
        new(false, [], 0, 400, message);
}

public sealed record PlatformSecurityAuditSummary(
    Guid Id,
    string EventType,
    Guid? UserId,
    string? Reason,
    string? ActionTaken,
    string? DetectedLineage,
    DateTime CreatedAtUtc);

public sealed record PlatformAuditQueryResult(
    bool IsSuccess,
    IReadOnlyList<PlatformSecurityAuditSummary> Items,
    int TotalCount,
    int StatusCode,
    string? ErrorMessage = null)
{
    public static PlatformAuditQueryResult Success(IReadOnlyList<PlatformSecurityAuditSummary> items, int totalCount) =>
        new(true, items, totalCount, 200);

    public static PlatformAuditQueryResult Forbidden(string message) =>
        new(false, [], 0, 403, message);

    public static PlatformAuditQueryResult BadRequest(string message) =>
        new(false, [], 0, 400, message);
}

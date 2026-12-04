namespace MaintenX.Api.Application.Tenancy.Contracts;

using MaintenX.Api.Domain.Tenants;
using Microsoft.AspNetCore.Http;

/// <summary>
/// Filter and pagination parameters for platform administrator tenant review queries.
/// </summary>
public sealed record TenantReviewFilter(
    TenantStatus? Status = null,
    string? SearchQuery = null,
    int Page = 1,
    int PageSize = 25);

/// <summary>
/// Summary projection of a tenant organization for platform review queues.
/// </summary>
public sealed record TenantReviewSummary(
    Guid Id,
    string Slug,
    string DisplayName,
    string Status,
    int ActiveMemberCount,
    int PendingMemberCount,
    DateTime CreatedAtUtc,
    DateTime UpdatedAtUtc,
    long Version);

/// <summary>
/// Summary projection of a durable tenant audit event.
/// </summary>
public sealed record TenantAuditEventSummary(
    Guid Id,
    Guid ActorUserId,
    string Action,
    string PreviousStatus,
    string NewStatus,
    string? Reason,
    DateTime CreatedAtUtc);

/// <summary>
/// Detailed tenant review projection including recent audit history.
/// </summary>
public sealed record TenantReviewDetail(
    Guid Id,
    string Slug,
    string DisplayName,
    string Status,
    DateTime CreatedAtUtc,
    DateTime UpdatedAtUtc,
    long Version,
    IReadOnlyList<TenantAuditEventSummary> RecentAuditEvents);

/// <summary>
/// Result contract for paginated platform tenant review listings.
/// </summary>
public sealed record TenantReviewListResult(
    bool IsSuccess,
    IReadOnlyList<TenantReviewSummary> Items,
    int TotalCount,
    int Page,
    int PageSize,
    int StatusCode,
    string? ErrorMessage = null)
{
    public static TenantReviewListResult Success(
        IReadOnlyList<TenantReviewSummary> items,
        int totalCount,
        int page,
        int pageSize) =>
        new(true, items, totalCount, page, pageSize, StatusCodes.Status200OK);

    public static TenantReviewListResult Forbidden(string message) =>
        new(false, [], 0, 1, 25, StatusCodes.Status403Forbidden, message);

    public static TenantReviewListResult BadRequest(string message) =>
        new(false, [], 0, 1, 25, StatusCodes.Status400BadRequest, message);
}

/// <summary>
/// Result contract for detailed platform tenant review inspection.
/// </summary>
public sealed record TenantReviewDetailResult(
    bool IsSuccess,
    TenantReviewDetail? Detail,
    int StatusCode,
    string? ErrorMessage = null)
{
    public static TenantReviewDetailResult Success(TenantReviewDetail detail) =>
        new(true, detail, StatusCodes.Status200OK);

    public static TenantReviewDetailResult Forbidden(string message) =>
        new(false, null, StatusCodes.Status403Forbidden, message);

    public static TenantReviewDetailResult NotFound(string message = "Tenant organization was not found.") =>
        new(false, null, StatusCodes.Status404NotFound, message);

    public static TenantReviewDetailResult BadRequest(string message) =>
        new(false, null, StatusCodes.Status400BadRequest, message);
}

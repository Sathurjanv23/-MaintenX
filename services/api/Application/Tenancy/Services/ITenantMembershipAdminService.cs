namespace MaintenX.Api.Application.Tenancy.Services;

using MaintenX.Api.Application.Tenancy.Contracts;
using MaintenX.Api.Application.Tenancy.Models;
using MaintenX.Api.Domain.Tenants;

/// <summary>
/// Authoritative tenant-scoped membership administration service.
/// Enforces <see cref="MaintenX.Api.Domain.Authorization.TenantPrivilegeRules"/>,
/// <see cref="MaintenX.Api.Application.Authorization.Services.ITenantPermissionEvaluator"/>,
/// and per-tenant PostgreSQL advisory lock serialization.
/// </summary>
public interface ITenantMembershipAdminService
{
    Task<TenantMembershipListResult> ListMembershipsAsync(
        int page = 1,
        int pageSize = 25,
        TenantMembershipStatus? status = null,
        CancellationToken cancellationToken = default);

    Task<TenantMembershipResult> SuspendMembershipAsync(
        Guid targetMembershipId,
        string reason,
        CancellationToken cancellationToken = default);

    Task<TenantMembershipResult> RestoreMembershipAsync(
        Guid targetMembershipId,
        string? reason = null,
        CancellationToken cancellationToken = default);

    Task<TenantMembershipResult> RevokeMembershipAsync(
        Guid targetMembershipId,
        string reason,
        CancellationToken cancellationToken = default);

    Task<TenantMembershipResult> AssignRoleAsync(
        Guid targetMembershipId,
        TenantMembershipRole newRole,
        string reason,
        CancellationToken cancellationToken = default);

    Task<TenantMembershipResult> TransferOwnershipAsync(
        Guid targetMembershipId,
        string reason,
        CancellationToken cancellationToken = default);
}

public sealed record TenantMembershipListResult(
    bool IsSuccess,
    IReadOnlyList<TenantMembershipResponse> Items,
    int TotalCount,
    int StatusCode,
    string? ErrorMessage = null)
{
    public static TenantMembershipListResult Success(IReadOnlyList<TenantMembershipResponse> items, int totalCount) =>
        new(true, items, totalCount, 200);

    public static TenantMembershipListResult Forbidden(string message) =>
        new(false, [], 0, 403, message);

    public static TenantMembershipListResult BadRequest(string message) =>
        new(false, [], 0, 400, message);
}

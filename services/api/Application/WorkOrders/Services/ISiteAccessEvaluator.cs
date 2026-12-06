namespace MaintenX.Api.Application.WorkOrders.Services;

using MaintenX.Api.Application.Assets.Contracts;
using MaintenX.Api.Domain.Tenants;

public sealed record SiteAssignmentResponse(
    Guid Id,
    Guid TenantId,
    Guid MembershipId,
    Guid UserId,
    Guid SiteId,
    string SiteCode,
    string SiteName,
    Guid GrantedByUserId,
    DateTime GrantedAtUtc,
    DateTime? RevokedAtUtc,
    long Version);

public sealed record GrantSiteAssignmentRequest(Guid MembershipId, Guid SiteId);

/// <summary>
/// Evaluates and manages per-site membership access within a tenant.
/// Owner and Administrator hold tenant-wide site authority; Member requires explicit active site assignment (deny-by-default).
/// </summary>
public interface ISiteAccessEvaluator
{
    Task<bool> HasSiteAccessAsync(
        Guid tenantId,
        Guid membershipId,
        TenantMembershipRole role,
        Guid siteId,
        CancellationToken ct = default);

    /// <summary>
    /// Returns null when the role has tenant-wide site authority (Owner/Administrator),
    /// or the explicit set of authorized site IDs for site-restricted roles (Member).
    /// </summary>
    Task<IReadOnlySet<Guid>?> GetAuthorizedSiteIdsAsync(
        Guid tenantId,
        Guid membershipId,
        TenantMembershipRole role,
        CancellationToken ct = default);

    Task<AssetOperationResult<IReadOnlyList<SiteAssignmentResponse>>> ListSiteAssignmentsAsync(
        Guid? membershipId = null,
        Guid? siteId = null,
        CancellationToken ct = default);

    Task<AssetOperationResult<SiteAssignmentResponse>> GrantSiteAssignmentAsync(
        GrantSiteAssignmentRequest request,
        CancellationToken ct = default);

    Task<AssetOperationResult<SiteAssignmentResponse>> RevokeSiteAssignmentAsync(
        Guid assignmentId,
        CancellationToken ct = default);
}

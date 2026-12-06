namespace MaintenX.Api.Application.Tenancy.Services;

using MaintenX.Api.Application.Tenancy.Contracts;

/// <summary>
/// Authoritative platform-level tenant review service for inspecting tenant organizations
/// and onboarding queues. Enforces <c>platform.tenants.read</c> via <c>IPlatformGrantResolver</c>.
/// </summary>
public interface IPlatformTenantReviewService
{
    /// <summary>
    /// Lists tenant organizations matching the supplied filter and pagination criteria.
    /// </summary>
    Task<TenantReviewListResult> ListTenantsAsync(
        TenantReviewFilter filter,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Retrieves detailed review metadata and recent audit history for a specific tenant.
    /// </summary>
    Task<TenantReviewDetailResult> GetTenantReviewAsync(
        Guid tenantId,
        CancellationToken cancellationToken = default);
}

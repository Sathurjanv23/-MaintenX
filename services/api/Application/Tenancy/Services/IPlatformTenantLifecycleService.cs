namespace MaintenX.Api.Application.Tenancy.Services;

using MaintenX.Api.Application.Tenancy.Models;

/// <summary>
/// Authoritative platform-level tenant lifecycle service for onboarding approval, activation,
/// suspension, and permanent deactivation.
/// Strictly authorizes each operation via <c>IPlatformGrantResolver</c> against exact platform permissions:
/// <list type="bullet">
/// <item><c>platform.tenants.activate</c> for onboarding approval and reactivation</item>
/// <item><c>platform.tenants.suspend</c> for temporary suspension</item>
/// <item><c>platform.tenants.deactivate</c> for permanent deactivation</item>
/// </list>
/// </summary>
public interface IPlatformTenantLifecycleService
{
    Task<TenantLifecycleResult> ApproveOrActivateAsync(
        Guid tenantId,
        string? reason = null,
        long? expectedVersion = null,
        CancellationToken cancellationToken = default);

    Task<TenantLifecycleResult> SuspendAsync(
        Guid tenantId,
        string reason,
        long? expectedVersion = null,
        CancellationToken cancellationToken = default);

    Task<TenantLifecycleResult> DeactivateAsync(
        Guid tenantId,
        string reason,
        long? expectedVersion = null,
        CancellationToken cancellationToken = default);
}

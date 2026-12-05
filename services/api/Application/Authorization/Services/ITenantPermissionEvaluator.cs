namespace MaintenX.Api.Application.Authorization.Services;

using MaintenX.Api.Application.Authorization.Contracts;
using MaintenX.Api.Domain.Authorization;

/// <summary>
/// Authoritative server-side evaluator for tenant-scoped permissions.
/// Validates authenticated identity, active user eligibility, valid session,
/// verified tenant context, active tenant status, genuine active tenant membership,
/// and exact registered tenant-scoped permission mapping.
/// </summary>
public interface ITenantPermissionEvaluator
{
    /// <summary>
    /// Evaluates whether the current HTTP caller is authorized for <paramref name="permission"/>
    /// within the active verified tenant context (or optional explicit <paramref name="expectedTenantId"/>).
    /// </summary>
    Task<PermissionEvaluationResult> EvaluateAsync(
        PermissionKey? permission,
        Guid? expectedTenantId = null,
        CancellationToken cancellationToken = default);
}

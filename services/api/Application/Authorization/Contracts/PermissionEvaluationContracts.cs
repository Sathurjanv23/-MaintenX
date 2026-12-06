namespace MaintenX.Api.Application.Authorization.Contracts;

using MaintenX.Api.Domain.Authorization;
using MaintenX.Api.Domain.Tenants;

/// <summary>
/// Centralized permission evaluation result contract for both platform and tenant authorization evaluators.
/// </summary>
public sealed record PermissionEvaluationResult
{
    public bool IsAllowed { get; }
    public AuthorizationScopeKind Scope { get; }
    public Guid? UserId { get; }
    public Guid? TenantId { get; }
    public Guid? MembershipId { get; }
    public TenantMembershipRole? TenantRole { get; }
    public PermissionKey? Permission { get; }
    public string? DenialReason { get; }

    private PermissionEvaluationResult(
        bool isAllowed,
        AuthorizationScopeKind scope,
        Guid? userId,
        Guid? tenantId,
        Guid? membershipId,
        TenantMembershipRole? tenantRole,
        PermissionKey? permission,
        string? denialReason)
    {
        IsAllowed = isAllowed;
        Scope = scope;
        UserId = userId;
        TenantId = tenantId;
        MembershipId = membershipId;
        TenantRole = tenantRole;
        Permission = permission;
        DenialReason = denialReason;
    }

    public static PermissionEvaluationResult AllowTenant(
        Guid userId,
        Guid tenantId,
        Guid membershipId,
        TenantMembershipRole tenantRole,
        PermissionKey permission) =>
        new(true, AuthorizationScopeKind.Tenant, userId, tenantId, membershipId, tenantRole, permission, null);

    public static PermissionEvaluationResult DenyTenant(
        string denialReason,
        PermissionKey? permission = null,
        Guid? tenantId = null) =>
        new(false, AuthorizationScopeKind.Tenant, null, tenantId, null, null, permission, denialReason);
}

namespace MaintenX.Api.Application.Authorization.Policies;

using MaintenX.Api.Application.Authorization.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Logging;

/// <summary>
/// Server-side authorization handler evaluating <see cref="TenantPermissionRequirement"/>
/// against <see cref="ITenantPermissionEvaluator"/>.
/// Enforces fail-closed, database-backed evaluation of genuine active membership,
/// user account eligibility, session validity, and tenant role permissions.
/// </summary>
public sealed class TenantPermissionHandler : AuthorizationHandler<TenantPermissionRequirement>
{
    private readonly ITenantPermissionEvaluator _tenantPermissionEvaluator;
    private readonly ILogger<TenantPermissionHandler> _logger;

    public TenantPermissionHandler(
        ITenantPermissionEvaluator tenantPermissionEvaluator,
        ILogger<TenantPermissionHandler> logger)
    {
        _tenantPermissionEvaluator = tenantPermissionEvaluator ?? throw new ArgumentNullException(nameof(tenantPermissionEvaluator));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    protected override async Task HandleRequirementAsync(
        AuthorizationHandlerContext context,
        TenantPermissionRequirement requirement)
    {
        var result = await _tenantPermissionEvaluator.EvaluateAsync(requirement.Permission);
        if (result.IsAllowed)
        {
            context.Succeed(requirement);
        }
        else
        {
            _logger.LogWarning(
                "Tenant authorization denied for permission {Permission}. Reason: {Reason}",
                requirement.Permission.Value, result.DenialReason);
        }
    }
}

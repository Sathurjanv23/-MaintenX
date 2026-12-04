namespace MaintenX.UnitTests.Application.Authorization;

using System.Security.Claims;
using MaintenX.Api.Application.Authorization.Contracts;
using MaintenX.Api.Application.Authorization.Policies;
using MaintenX.Api.Application.Authorization.Services;
using MaintenX.Api.Domain.Authorization;
using MaintenX.Api.Domain.Tenants;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

public class PolicyAuthorizationHandlerTests
{
    private sealed class StubPlatformGrantResolver(PlatformGrantResolutionResult result) : IPlatformGrantResolver
    {
        public Task<PlatformGrantResolutionResult> ResolveAsync(PermissionKey? permission, CancellationToken cancellationToken = default) =>
            Task.FromResult(result);
    }

    private sealed class StubTenantPermissionEvaluator(PermissionEvaluationResult result) : ITenantPermissionEvaluator
    {
        public Task<PermissionEvaluationResult> EvaluateAsync(
            PermissionKey? permission,
            Guid? expectedTenantId = null,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(result);
    }

    [Fact]
    public async Task PlatformPermissionHandler_AllowedByResolver_Succeeds()
    {
        var stubResolver = new StubPlatformGrantResolver(PlatformGrantResolutionResult.Allow(
            Guid.NewGuid(), Guid.NewGuid(), PlatformRole.PlatformAdministrator, PermissionCatalog.Platform.TenantsRead));

        var handler = new PlatformPermissionHandler(stubResolver, NullLogger<PlatformPermissionHandler>.Instance);
        var requirement = new PlatformPermissionRequirement(PermissionCatalog.Platform.TenantsRead);
        var context = new AuthorizationHandlerContext([requirement], new ClaimsPrincipal(), null);

        await handler.HandleAsync(context);

        Assert.True(context.HasSucceeded);
    }

    [Fact]
    public async Task PlatformPermissionHandler_DeniedByResolver_FailsClosed()
    {
        var stubResolver = new StubPlatformGrantResolver(PlatformGrantResolutionResult.Deny("NoActivePlatformGrant"));

        var handler = new PlatformPermissionHandler(stubResolver, NullLogger<PlatformPermissionHandler>.Instance);
        var requirement = new PlatformPermissionRequirement(PermissionCatalog.Platform.TenantsRead);
        var context = new AuthorizationHandlerContext([requirement], new ClaimsPrincipal(), null);

        await handler.HandleAsync(context);

        Assert.False(context.HasSucceeded);
    }

    [Fact]
    public async Task TenantPermissionHandler_AllowedByEvaluator_Succeeds()
    {
        var evaluator = new StubTenantPermissionEvaluator(PermissionEvaluationResult.AllowTenant(
            Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), TenantMembershipRole.Owner, PermissionCatalog.Tenant.SettingsUpdate));
        var handler = new TenantPermissionHandler(evaluator, NullLogger<TenantPermissionHandler>.Instance);

        var requirement = new TenantPermissionRequirement(PermissionCatalog.Tenant.SettingsUpdate);
        var context = new AuthorizationHandlerContext([requirement], new ClaimsPrincipal(), null);

        await handler.HandleAsync(context);

        Assert.True(context.HasSucceeded);
    }

    [Fact]
    public async Task TenantPermissionHandler_DeniedByEvaluator_FailsClosed()
    {
        var evaluator = new StubTenantPermissionEvaluator(PermissionEvaluationResult.DenyTenant(
            "InsufficientTenantRolePermissions", PermissionCatalog.Tenant.SettingsUpdate));
        var handler = new TenantPermissionHandler(evaluator, NullLogger<TenantPermissionHandler>.Instance);

        var requirement = new TenantPermissionRequirement(PermissionCatalog.Tenant.SettingsUpdate);
        var context = new AuthorizationHandlerContext([requirement], new ClaimsPrincipal(), null);

        await handler.HandleAsync(context);

        Assert.False(context.HasSucceeded);
    }

    [Fact]
    public void PlatformPermissionRequirement_RejectsTenantScopedPermission()
    {
        Assert.Throws<ArgumentException>(() =>
            new PlatformPermissionRequirement(PermissionCatalog.Tenant.MetadataRead));
    }

    [Fact]
    public void TenantPermissionRequirement_RejectsPlatformScopedPermission()
    {
        Assert.Throws<ArgumentException>(() =>
            new TenantPermissionRequirement(PermissionCatalog.Platform.TenantsRead));
    }

    [Fact]
    public void ConventionExtensions_ProduceExpectedPolicyNames()
    {
        Assert.Equal("Platform:platform.tenants.read",
            PermissionEndpointConventionBuilderExtensions.GetPlatformPolicyName(PermissionCatalog.Platform.TenantsRead));

        Assert.Equal("Tenant:tenant.settings.update",
            PermissionEndpointConventionBuilderExtensions.GetTenantPolicyName(PermissionCatalog.Tenant.SettingsUpdate));
    }
}

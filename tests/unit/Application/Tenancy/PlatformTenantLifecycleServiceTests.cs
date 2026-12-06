namespace MaintenX.UnitTests.Application.Tenancy;

using MaintenX.Api.Application.Authorization.Contracts;
using MaintenX.Api.Application.Authorization.Services;
using MaintenX.Api.Application.Tenancy.Services;
using MaintenX.Api.Domain.Authorization;
using MaintenX.Api.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

public class PlatformTenantLifecycleServiceTests
{
    private static MaintenXDbContext CreateUnusedContext()
    {
        var options = new DbContextOptionsBuilder<MaintenXDbContext>()
            .UseNpgsql("Host=localhost;Database=unused;Username=unused;Password=unused")
            .Options;

        return new MaintenXDbContext(options);
    }

    private sealed class StubGrantResolver(PlatformGrantResolutionResult result) : IPlatformGrantResolver
    {
        public PermissionKey? LastRequestedPermission { get; private set; }

        public Task<PlatformGrantResolutionResult> ResolveAsync(PermissionKey? permission, CancellationToken cancellationToken = default)
        {
            LastRequestedPermission = permission;
            return Task.FromResult(result);
        }
    }

    [Fact]
    public async Task ApproveOrActivateAsync_Unauthorized_Returns403AndRequestsTenantsActivate()
    {
        var resolver = new StubGrantResolver(PlatformGrantResolutionResult.Deny("NoActivePlatformGrant"));
        var service = new PlatformTenantLifecycleService(
            CreateUnusedContext(),
            resolver,
            TimeProvider.System,
            NullLogger<PlatformTenantLifecycleService>.Instance);

        var result = await service.ApproveOrActivateAsync(Guid.NewGuid());

        Assert.False(result.IsSuccess);
        Assert.Equal(StatusCodes.Status403Forbidden, result.StatusCode);
        Assert.Equal(PermissionCatalog.Platform.TenantsActivate, resolver.LastRequestedPermission);
    }

    [Fact]
    public async Task SuspendAsync_Unauthorized_Returns403AndRequestsTenantsSuspend()
    {
        var resolver = new StubGrantResolver(PlatformGrantResolutionResult.Deny("NoActivePlatformGrant"));
        var service = new PlatformTenantLifecycleService(
            CreateUnusedContext(),
            resolver,
            TimeProvider.System,
            NullLogger<PlatformTenantLifecycleService>.Instance);

        var result = await service.SuspendAsync(Guid.NewGuid(), "Valid suspension reason");

        Assert.False(result.IsSuccess);
        Assert.Equal(StatusCodes.Status403Forbidden, result.StatusCode);
        Assert.Equal(PermissionCatalog.Platform.TenantsSuspend, resolver.LastRequestedPermission);
    }

    [Fact]
    public async Task DeactivateAsync_Unauthorized_Returns403AndRequestsTenantsDeactivate()
    {
        var resolver = new StubGrantResolver(PlatformGrantResolutionResult.Deny("NoActivePlatformGrant"));
        var service = new PlatformTenantLifecycleService(
            CreateUnusedContext(),
            resolver,
            TimeProvider.System,
            NullLogger<PlatformTenantLifecycleService>.Instance);

        var result = await service.DeactivateAsync(Guid.NewGuid(), "Valid deactivation reason");

        Assert.False(result.IsSuccess);
        Assert.Equal(StatusCodes.Status403Forbidden, result.StatusCode);
        Assert.Equal(PermissionCatalog.Platform.TenantsDeactivate, resolver.LastRequestedPermission);
    }

    [Fact]
    public async Task ApproveOrActivateAsync_InvalidExpectedVersion_Returns400()
    {
        var resolver = new StubGrantResolver(PlatformGrantResolutionResult.Allow(
            Guid.NewGuid(), Guid.NewGuid(), PlatformRole.PlatformAdministrator, PermissionCatalog.Platform.TenantsActivate));
        var service = new PlatformTenantLifecycleService(
            CreateUnusedContext(),
            resolver,
            TimeProvider.System,
            NullLogger<PlatformTenantLifecycleService>.Instance);

        var result = await service.ApproveOrActivateAsync(Guid.NewGuid(), expectedVersion: 0);

        Assert.False(result.IsSuccess);
        Assert.Equal(StatusCodes.Status400BadRequest, result.StatusCode);
    }
}

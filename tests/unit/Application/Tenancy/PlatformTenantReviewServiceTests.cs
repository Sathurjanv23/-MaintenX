namespace MaintenX.UnitTests.Application.Tenancy;

using MaintenX.Api.Application.Authorization.Contracts;
using MaintenX.Api.Application.Authorization.Services;
using MaintenX.Api.Application.Tenancy.Contracts;
using MaintenX.Api.Application.Tenancy.Services;
using MaintenX.Api.Domain.Authorization;
using MaintenX.Api.Domain.Tenants;
using MaintenX.Api.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

public class PlatformTenantReviewServiceTests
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
    public async Task ListTenantsAsync_UnauthorizedCaller_Returns403Forbidden()
    {
        var resolver = new StubGrantResolver(PlatformGrantResolutionResult.Deny("NoActivePlatformGrant"));
        var service = new PlatformTenantReviewService(
            CreateUnusedContext(),
            resolver,
            NullLogger<PlatformTenantReviewService>.Instance);

        var result = await service.ListTenantsAsync(new TenantReviewFilter());

        Assert.False(result.IsSuccess);
        Assert.Equal(StatusCodes.Status403Forbidden, result.StatusCode);
        Assert.Equal(PermissionCatalog.Platform.TenantsRead, resolver.LastRequestedPermission);
    }

    [Theory]
    [InlineData(0, 25)]
    [InlineData(-1, 25)]
    [InlineData(1, 0)]
    [InlineData(1, 101)]
    public async Task ListTenantsAsync_InvalidPagination_Returns400BadRequest(int page, int pageSize)
    {
        var resolver = new StubGrantResolver(PlatformGrantResolutionResult.Allow(
            Guid.NewGuid(), Guid.NewGuid(), PlatformRole.PlatformAdministrator, PermissionCatalog.Platform.TenantsRead));
        var service = new PlatformTenantReviewService(
            CreateUnusedContext(),
            resolver,
            NullLogger<PlatformTenantReviewService>.Instance);

        var result = await service.ListTenantsAsync(new TenantReviewFilter(Page: page, PageSize: pageSize));

        Assert.False(result.IsSuccess);
        Assert.Equal(StatusCodes.Status400BadRequest, result.StatusCode);
    }

    [Fact]
    public async Task GetTenantReviewAsync_EmptyTenantId_Returns400BadRequest()
    {
        var resolver = new StubGrantResolver(PlatformGrantResolutionResult.Allow(
            Guid.NewGuid(), Guid.NewGuid(), PlatformRole.PlatformAdministrator, PermissionCatalog.Platform.TenantsRead));
        var service = new PlatformTenantReviewService(
            CreateUnusedContext(),
            resolver,
            NullLogger<PlatformTenantReviewService>.Instance);

        var result = await service.GetTenantReviewAsync(Guid.Empty);

        Assert.False(result.IsSuccess);
        Assert.Equal(StatusCodes.Status400BadRequest, result.StatusCode);
    }

    [Fact]
    public async Task GetTenantReviewAsync_UnauthorizedCaller_Returns403Forbidden()
    {
        var resolver = new StubGrantResolver(PlatformGrantResolutionResult.Deny("NoActivePlatformGrant"));
        var service = new PlatformTenantReviewService(
            CreateUnusedContext(),
            resolver,
            NullLogger<PlatformTenantReviewService>.Instance);

        var result = await service.GetTenantReviewAsync(Guid.NewGuid());

        Assert.False(result.IsSuccess);
        Assert.Equal(StatusCodes.Status403Forbidden, result.StatusCode);
        Assert.Equal(PermissionCatalog.Platform.TenantsRead, resolver.LastRequestedPermission);
    }
}

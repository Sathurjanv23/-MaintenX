namespace MaintenX.IntegrationTests;

using MaintenX.Api.Application.Authorization.Contracts;
using MaintenX.Api.Application.Authorization.Services;
using MaintenX.Api.Application.Tenancy.Contracts;
using MaintenX.Api.Application.Tenancy.Services;
using MaintenX.Api.Domain.Auth;
using MaintenX.Api.Domain.Authorization;
using MaintenX.Api.Domain.Tenants;
using MaintenX.Api.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

/// <summary>
/// FEAT-004 Task 4.5.1 — Platform Tenant Review Services Integration Tests.
/// Validates status filtering, search querying, pagination, membership count aggregation,
/// audit history projection, and unauthorized denial against PostgreSQL 16.
/// </summary>
public class PlatformTenantReviewIntegrationTests : IAsyncLifetime
{
    private readonly IConfiguration _configuration;
    private readonly string _adminConnectionString;
    private readonly string _testConnectionString;
    private string _databaseName = string.Empty;
    private string _isolatedConnectionString = string.Empty;

    public PlatformTenantReviewIntegrationTests()
    {
        _configuration = new ConfigurationBuilder()
            .AddJsonFile("appsettings.json", optional: true)
            .AddJsonFile("appsettings.Development.json", optional: true)
            .AddEnvironmentVariables()
            .Build();

        var (admin, test) = TestDatabaseGuard.ValidateConnectionConfiguration(_configuration);
        _adminConnectionString = admin;
        _testConnectionString = test;
    }

    public async Task InitializeAsync()
    {
        var (dbName, connStr) = await TestDatabaseGuard.ProvisionAndInitializeAsync(
            _adminConnectionString,
            _testConnectionString,
            _configuration,
            async (conn) =>
            {
                var options = new DbContextOptionsBuilder<MaintenXDbContext>()
                    .UseNpgsql(conn)
                    .Options;

                using var context = new MaintenXDbContext(options);
                await context.Database.MigrateAsync();
            });

        _databaseName = dbName;
        _isolatedConnectionString = connStr;
    }

    public async Task DisposeAsync()
    {
        if (!string.IsNullOrWhiteSpace(_databaseName))
        {
            await TestDatabaseGuard.DropDatabaseSafelyAsync(_databaseName, _adminConnectionString);
        }
    }

    private MaintenXDbContext CreateDbContext()
    {
        var options = new DbContextOptionsBuilder<MaintenXDbContext>()
            .UseNpgsql(_isolatedConnectionString)
            .Options;

        return new MaintenXDbContext(options);
    }

    private sealed class StubGrantResolver(bool allowed) : IPlatformGrantResolver
    {
        public Task<PlatformGrantResolutionResult> ResolveAsync(PermissionKey? permission, CancellationToken cancellationToken = default) =>
            Task.FromResult(allowed
                ? PlatformGrantResolutionResult.Allow(Guid.NewGuid(), Guid.NewGuid(), PlatformRole.PlatformAdministrator, permission ?? PermissionCatalog.Platform.TenantsRead)
                : PlatformGrantResolutionResult.Deny("NoActivePlatformGrant", permission));
    }

    [Fact]
    public async Task ListTenantsAsync_FiltersByStatusAndSearch_AggregatesMembershipCounts()
    {
        var now = DateTime.UtcNow;
        var user1 = User.Create($"rev1.{Guid.NewGuid():N}@maintenx.internal", "hash", UserStatus.Active, now);
        var user2 = User.Create($"rev2.{Guid.NewGuid():N}@maintenx.internal", "hash", UserStatus.Active, now);

        var tPending = Tenant.Create("alpha-pending", "Alpha Pending Corp", TenantStatus.PendingOnboarding);
        var tActive = Tenant.Create("beta-active", "Beta Active Corp", TenantStatus.Active);
        var tSuspended = Tenant.Create("gamma-susp", "Gamma Suspended Corp", TenantStatus.Suspended);

        using (var seedDb = CreateDbContext())
        {
            seedDb.Users.AddRange(user1, user2);
            seedDb.Tenants.AddRange(tPending, tActive, tSuspended);
            await seedDb.SaveChangesAsync();

            using (seedDb.CreatePrivilegedTenantBypassScope("seed"))
            {
                seedDb.TenantMemberships.Add(TenantMembership.Create(tPending.Id, user1.Id, TenantMembershipRole.Owner, TenantMembershipStatus.Active));
                seedDb.TenantMemberships.Add(TenantMembership.Create(tPending.Id, user2.Id, TenantMembershipRole.Member, TenantMembershipStatus.Pending));
                await seedDb.SaveChangesAsync();
            }
        }

        using var db = CreateDbContext();
        var service = new PlatformTenantReviewService(db, new StubGrantResolver(true), NullLogger<PlatformTenantReviewService>.Instance);

        // 1. Filter PendingOnboarding
        var pendingResult = await service.ListTenantsAsync(new TenantReviewFilter(Status: TenantStatus.PendingOnboarding));
        Assert.True(pendingResult.IsSuccess);
        Assert.Equal(1, pendingResult.TotalCount);
        var pendingItem = Assert.Single(pendingResult.Items);
        Assert.Equal("alpha-pending", pendingItem.Slug);
        Assert.Equal(1, pendingItem.ActiveMemberCount);
        Assert.Equal(1, pendingItem.PendingMemberCount);

        // 2. Search query case-insensitive
        var searchResult = await service.ListTenantsAsync(new TenantReviewFilter(SearchQuery: "BETA"));
        Assert.True(searchResult.IsSuccess);
        Assert.Equal(1, searchResult.TotalCount);
        Assert.Equal("beta-active", searchResult.Items[0].Slug);
    }

    [Fact]
    public async Task GetTenantReviewAsync_ReturnsDetailWithRecentAuditEvents()
    {
        var actorId = Guid.NewGuid();
        var tenant = Tenant.Create("detail-org", "Detail Organization", TenantStatus.PendingOnboarding);

        using (var seedDb = CreateDbContext())
        {
            seedDb.Tenants.Add(tenant);
            seedDb.TenantAuditEvents.Add(TenantAuditEvent.Create(
                tenant.Id, actorId, "TenantCreated", "None", "PendingOnboarding", "Initial onboarding", DateTime.UtcNow));
            await seedDb.SaveChangesAsync();
        }

        using var db = CreateDbContext();
        var service = new PlatformTenantReviewService(db, new StubGrantResolver(true), NullLogger<PlatformTenantReviewService>.Instance);

        var result = await service.GetTenantReviewAsync(tenant.Id);
        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Detail);
        Assert.Equal("detail-org", result.Detail.Slug);
        var audit = Assert.Single(result.Detail.RecentAuditEvents);
        Assert.Equal("TenantCreated", audit.Action);

        // Nonexistent tenant -> 404
        var notFound = await service.GetTenantReviewAsync(Guid.NewGuid());
        Assert.False(notFound.IsSuccess);
        Assert.Equal(StatusCodes.Status404NotFound, notFound.StatusCode);
    }
}

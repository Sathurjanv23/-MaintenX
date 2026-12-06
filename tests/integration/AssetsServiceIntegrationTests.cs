namespace MaintenX.IntegrationTests;

using MaintenX.Api.Application.Assets.Contracts;
using MaintenX.Api.Application.Assets.Services;
using MaintenX.Api.Application.Authorization.Contracts;
using MaintenX.Api.Application.Authorization.Services;
using MaintenX.Api.Application.Facilities.Contracts;
using MaintenX.Api.Application.Facilities.Services;
using MaintenX.Api.Application.Tenancy.Context;
using MaintenX.Api.Application.WorkOrders.Services;
using MaintenX.Api.Domain.Assets;
using MaintenX.Api.Domain.Authorization;
using MaintenX.Api.Domain.Facilities;
using MaintenX.Api.Domain.Tenants;
using MaintenX.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

public sealed class AssetsServiceIntegrationTests : IAsyncLifetime
{
    private readonly IConfiguration _configuration;
    private readonly string _adminConnectionString;
    private readonly string _testConnectionString;
    private string _databaseName = string.Empty;
    private string _isolatedConnectionString = string.Empty;

    public AssetsServiceIntegrationTests()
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
            async conn =>
            {
                var options = new DbContextOptionsBuilder<MaintenXDbContext>().UseNpgsql(conn).Options;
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

    private MaintenXDbContext CreateDbContext(ITenantContextAccessor? accessor = null) =>
        new(new DbContextOptionsBuilder<MaintenXDbContext>().UseNpgsql(_isolatedConnectionString).Options, accessor);

    private sealed class StubEvaluator(Guid tenantId, Guid userId, TenantMembershipRole role) : ITenantPermissionEvaluator
    {
        public Task<PermissionEvaluationResult> EvaluateAsync(
            PermissionKey? requiredPermission,
            Guid? targetTenantId = null,
            CancellationToken cancellationToken = default)
        {
            var allowed = requiredPermission is not null && TenantRolePermissionMap.HasPermission(role, requiredPermission);
            return Task.FromResult(allowed
                ? PermissionEvaluationResult.AllowTenant(userId, tenantId, Guid.NewGuid(), role, requiredPermission!)
                : PermissionEvaluationResult.DenyTenant("Denied", requiredPermission, tenantId));
        }
    }

    [Fact]
    public async Task AssetLifecycle_FacilityArchiveGuard_AndConcurrency_WorkEndToEnd()
    {
        var now = DateTime.UtcNow;
        var tenant = Tenant.Create("ast-svc", "Asset Service Org", TenantStatus.Active);
        var ownerId = Guid.NewGuid();
        using (var seed = CreateDbContext())
        {
            seed.Tenants.Add(tenant);
            await seed.SaveChangesAsync();
        }

        var accessor = new TenantContextAccessor();
        accessor.SetContext(new TenantContext(tenant.Id, tenant.Slug, tenant.DisplayName, ownerId, Guid.NewGuid(), TenantMembershipRole.Owner, TenantMembershipStatus.Active, now));

        using var db = CreateDbContext(accessor);
        var ownerEval = new StubEvaluator(tenant.Id, ownerId, TenantMembershipRole.Owner);
        var facSvc = new FacilityService(db, ownerEval, new SiteAccessEvaluator(db, ownerEval, TimeProvider.System), TimeProvider.System, NullLogger<FacilityService>.Instance);
        var astSvc = new AssetService(db, ownerEval, TimeProvider.System, NullLogger<AssetService>.Instance);

        var siteRes = await facSvc.CreateSiteAsync(new CreateSiteRequest("HQ", "Headquarters"));
        Assert.True(siteRes.IsSuccess, siteRes.ErrorMessage);
        var site = siteRes.Data!;

        var catRes = await astSvc.CreateCategoryAsync(new CreateAssetCategoryRequest("HVAC", "HVAC Systems"));
        Assert.True(catRes.IsSuccess, catRes.ErrorMessage);
        var cat = catRes.Data!;

        var created = await astSvc.CreateAssetAsync(new CreateAssetRequest(
            cat.Id, "AHU-01", "Air Handler 1", site.Id,
            WarrantyStartDate: DateOnly.FromDateTime(now.AddDays(-10)),
            WarrantyEndDate: DateOnly.FromDateTime(now.AddDays(15))));
        Assert.True(created.IsSuccess);
        Assert.Equal("ExpiringSoon", created.Data!.WarrantyStatus);

        // Cannot archive site or category while active asset exists
        var siteArchiveBlocked = await facSvc.ArchiveSiteAsync(site.Id, site.Version);
        Assert.Equal(409, siteArchiveBlocked.StatusCode);
        Assert.Equal("ACTIVE_ASSETS_EXIST", siteArchiveBlocked.ErrorCode);

        var catArchiveBlocked = await astSvc.ArchiveCategoryAsync(cat.Id, cat.Version);
        Assert.Equal(AssetOperationErrorKind.Conflict, catArchiveBlocked.ErrorKind);
        Assert.Equal("ACTIVE_ASSETS_EXIST", catArchiveBlocked.ErrorCode);

        // Status change + stale version check
        var statusRes = await astSvc.ChangeAssetStatusAsync(created.Data.Id, new ChangeAssetStatusRequest(AssetStatus.UnderMaintenance, created.Data.Version, "Scheduled PM"));
        Assert.True(statusRes.IsSuccess);
        Assert.Equal(2, statusRes.Data!.Version);

        var staleRes = await astSvc.ChangeAssetStatusAsync(created.Data.Id, new ChangeAssetStatusRequest(AssetStatus.Operational, 1, "Stale"));
        Assert.Equal(AssetOperationErrorKind.Conflict, staleRes.ErrorKind);

        // Archive asset -> now site & category can be archived
        var archAsset = await astSvc.ArchiveAssetAsync(created.Data.Id, new AssetLifecycleActionRequest(statusRes.Data.Version, "Decommissioned"));
        Assert.True(archAsset.IsSuccess);

        var catArchOk = await astSvc.ArchiveCategoryAsync(cat.Id, cat.Version);
        Assert.True(catArchOk.IsSuccess);

        var siteArchOk = await facSvc.ArchiveSiteAsync(site.Id, site.Version);
        Assert.True(siteArchOk.IsSuccess);

        // History recorded atomically
        var history = await astSvc.ListAssetHistoryAsync(created.Data.Id);
        Assert.True(history.IsSuccess);
        Assert.Equal(3, history.Data!.TotalCount);
    }
}

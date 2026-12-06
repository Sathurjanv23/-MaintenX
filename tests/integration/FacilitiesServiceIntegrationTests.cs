namespace MaintenX.IntegrationTests;

using MaintenX.Api.Application.Authorization.Contracts;
using MaintenX.Api.Application.Authorization.Services;
using MaintenX.Api.Application.Facilities.Contracts;
using MaintenX.Api.Application.Facilities.Services;
using MaintenX.Api.Application.Tenancy.Context;
using MaintenX.Api.Domain.Authorization;
using MaintenX.Api.Domain.Facilities;
using MaintenX.Api.Domain.Tenants;
using MaintenX.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

public sealed class FacilitiesServiceIntegrationTests : IAsyncLifetime
{
    private readonly IConfiguration _configuration;
    private readonly string _adminConnectionString;
    private readonly string _testConnectionString;
    private string _databaseName = string.Empty;
    private string _isolatedConnectionString = string.Empty;

    public FacilitiesServiceIntegrationTests()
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

    private MaintenXDbContext CreateDbContext(ITenantContextAccessor? accessor = null) =>
        new(new DbContextOptionsBuilder<MaintenXDbContext>()
            .UseNpgsql(_isolatedConnectionString)
            .Options,
            accessor);

    private sealed class StubEvaluator : ITenantPermissionEvaluator
    {
        private readonly TenantContext _ctx;
        private readonly bool _canManage;

        public StubEvaluator(Guid tenantId, Guid userId, TenantMembershipRole role, bool canManage)
        {
            _ctx = new TenantContext(tenantId, "fac-svc", "Facility Service Org", userId, Guid.NewGuid(), role, TenantMembershipStatus.Active, DateTime.UtcNow);
            _canManage = canManage;
        }

        public Task<PermissionEvaluationResult> EvaluateCurrentAsync(PermissionKey requiredPermission, CancellationToken cancellationToken = default)
        {
            if (requiredPermission == PermissionCatalog.Tenant.FacilitiesManage && !_canManage)
            {
                return Task.FromResult(PermissionEvaluationResult.Denied(PermissionEvaluationFailureReason.InsufficientPermissions, "Denied"));
            }

            return Task.FromResult(PermissionEvaluationResult.Allowed(_ctx));
        }

        public Task<PermissionEvaluationResult> EvaluateForTenantAsync(Guid tenantId, PermissionKey requiredPermission, CancellationToken cancellationToken = default)
            => EvaluateCurrentAsync(requiredPermission, cancellationToken);
    }

    [Fact]
    public async Task FacilityHierarchy_CrudArchiveRestoreAndConcurrency_EnforcesInvariants()
    {
        var now = DateTime.UtcNow;
        var tenant = Tenant.Create("fac-svc", "Facility Service Org", TenantStatus.Active);
        var tenantOther = Tenant.Create("fac-other", "Other Org", TenantStatus.Active);
        var userId = Guid.NewGuid();

        using (var seedDb = CreateDbContext())
        {
            seedDb.Tenants.AddRange(tenant, tenantOther);
            await seedDb.SaveChangesAsync();
        }

        var accessor = new TenantContextAccessor();
        accessor.SetContext(new TenantContext(tenant.Id, tenant.Slug, tenant.DisplayName, userId, Guid.NewGuid(), TenantMembershipRole.Administrator, TenantMembershipStatus.Active, now));

        using var db = CreateDbContext(accessor);
        var svc = new FacilityService(db, new StubEvaluator(tenant.Id, userId, TenantMembershipRole.Administrator, true), TimeProvider.System, NullLogger<FacilityService>.Instance);

        var siteRes = await svc.CreateSiteAsync(new CreateSiteRequest("hq-01", "Main Campus"));
        Assert.True(siteRes.IsSuccess);
        var siteId = siteRes.Data!.Id;

        var bldRes = await svc.CreateBuildingAsync(new CreateBuildingRequest(siteId, "bld-a", "Building A"));
        Assert.True(bldRes.IsSuccess);
        var bldId = bldRes.Data!.Id;

        var floorRes = await svc.CreateFloorAsync(new CreateFloorRequest(bldId, -1, "b1", "Basement 1"));
        Assert.True(floorRes.IsSuccess);
        var floorId = floorRes.Data!.Id;

        var unitRes = await svc.CreateUnitAsync(new CreateFacilityUnitRequest(floorId, "rm-1", "Boiler Room", "Mechanical"));
        Assert.True(unitRes.IsSuccess);
        var unitId = unitRes.Data!.Id;

        // Archiving site with active building must fail (409 ACTIVE_CHILDREN_EXIST)
        var archiveSiteFail = await svc.ArchiveSiteAsync(siteId, siteRes.Data.Version);
        Assert.False(archiveSiteFail.IsSuccess);
        Assert.Equal("ACTIVE_CHILDREN_EXIST", archiveSiteFail.ErrorCode);

        // Archive bottom-up: unit -> floor -> building -> site
        Assert.True((await svc.ArchiveUnitAsync(unitId, unitRes.Data.Version)).IsSuccess);
        Assert.True((await svc.ArchiveFloorAsync(floorId, floorRes.Data.Version)).IsSuccess);
        Assert.True((await svc.ArchiveBuildingAsync(bldId, bldRes.Data.Version)).IsSuccess);
        var archivedSite = await svc.ArchiveSiteAsync(siteId, siteRes.Data.Version);
        Assert.True(archivedSite.IsSuccess);

        // Creating child under archived site must fail (409 PARENT_ARCHIVED)
        var createUnderArchived = await svc.CreateBuildingAsync(new CreateBuildingRequest(siteId, "bld-b", "Building B"));
        Assert.False(createUnderArchived.IsSuccess);
        Assert.Equal("PARENT_ARCHIVED", createUnderArchived.ErrorCode);

        // Stale version on restore must fail (409 CONCURRENCY_CONFLICT)
        var staleRestore = await svc.RestoreSiteAsync(siteId, 1);
        Assert.False(staleRestore.IsSuccess);
        Assert.Equal("CONCURRENCY_CONFLICT", staleRestore.ErrorCode);

        // Valid restore
        var restoredSite = await svc.RestoreSiteAsync(siteId, archivedSite.Data!.Version);
        Assert.True(restoredSite.IsSuccess);

        // Member without FacilitiesManage is denied (403)
        var memberSvc = new FacilityService(db, new StubEvaluator(tenant.Id, userId, TenantMembershipRole.Member, false), TimeProvider.System, NullLogger<FacilityService>.Instance);
        var memberCreate = await memberSvc.CreateSiteAsync(new CreateSiteRequest("hq-02", "Denied"));
        Assert.False(memberCreate.IsSuccess);
        Assert.Equal(403, memberCreate.StatusCode);

        // Cross-tenant lookup returns 404
        var otherAccessor = new TenantContextAccessor();
        otherAccessor.SetContext(new TenantContext(tenantOther.Id, tenantOther.Slug, tenantOther.DisplayName, userId, Guid.NewGuid(), TenantMembershipRole.Owner, TenantMembershipStatus.Active, now));
        using var otherDb = CreateDbContext(otherAccessor);
        var otherSvc = new FacilityService(otherDb, new StubEvaluator(tenantOther.Id, userId, TenantMembershipRole.Owner, true), TimeProvider.System, NullLogger<FacilityService>.Instance);
        var crossLookup = await otherSvc.GetSiteAsync(siteId);
        Assert.False(crossLookup.IsSuccess);
        Assert.Equal(404, crossLookup.StatusCode);
    }

    [Fact]
    public async Task ConcurrentArchiveAndChildCreation_SerializesCleanly()
    {
        var now = DateTime.UtcNow;
        var tenant = Tenant.Create("fac-conc", "Concurrent Fac Org", TenantStatus.Active);
        var userId = Guid.NewGuid();

        using (var seedDb = CreateDbContext())
        {
            seedDb.Tenants.Add(tenant);
            await seedDb.SaveChangesAsync();
        }

        var accessor = new TenantContextAccessor();
        accessor.SetContext(new TenantContext(tenant.Id, tenant.Slug, tenant.DisplayName, userId, Guid.NewGuid(), TenantMembershipRole.Owner, TenantMembershipStatus.Active, now));

        Guid siteId;
        long siteVersion;
        using (var dbSeed = CreateDbContext(accessor))
        {
            var svc = new FacilityService(dbSeed, new StubEvaluator(tenant.Id, userId, TenantMembershipRole.Owner, true), TimeProvider.System, NullLogger<FacilityService>.Instance);
            var siteRes = await svc.CreateSiteAsync(new CreateSiteRequest("conc-01", "Concurrent Site"));
            siteId = siteRes.Data!.Id;
            siteVersion = siteRes.Data.Version;
        }

        using var db1 = CreateDbContext(accessor);
        using var db2 = CreateDbContext(accessor);
        var svc1 = new FacilityService(db1, new StubEvaluator(tenant.Id, userId, TenantMembershipRole.Owner, true), TimeProvider.System, NullLogger<FacilityService>.Instance);
        var svc2 = new FacilityService(db2, new StubEvaluator(tenant.Id, userId, TenantMembershipRole.Owner, true), TimeProvider.System, NullLogger<FacilityService>.Instance);

        var t1 = svc1.ArchiveSiteAsync(siteId, siteVersion);
        var t2 = svc2.CreateBuildingAsync(new CreateBuildingRequest(siteId, "b-1", "Building 1"));
        var results = await Task.WhenAll(t1.ContinueWith(x => x.Result.IsSuccess), t2.ContinueWith(x => x.Result.IsSuccess));

        // Exactly one succeeds: either archive ran first (create fails PARENT_ARCHIVED) or create ran first (archive fails ACTIVE_CHILDREN_EXIST)
        Assert.Equal(1, results.Count(ok => ok));
    }
}

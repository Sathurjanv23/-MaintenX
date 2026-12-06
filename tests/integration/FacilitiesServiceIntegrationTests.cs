namespace MaintenX.IntegrationTests;

using MaintenX.Api.Application.Authorization.Contracts;
using MaintenX.Api.Application.Authorization.Services;
using MaintenX.Api.Application.Facilities.Contracts;
using MaintenX.Api.Application.Facilities.Services;
using MaintenX.Api.Application.Tenancy.Context;
using MaintenX.Api.Application.WorkOrders.Services;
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
        private readonly Guid _tenantId;
        private readonly Guid _userId;
        private readonly Guid _membershipId;
        private readonly TenantMembershipRole _role;
        private readonly bool _canManage;

        public StubEvaluator(Guid tenantId, Guid userId, TenantMembershipRole role, bool canManage, Guid? membershipId = null)
        {
            _tenantId = tenantId;
            _userId = userId;
            _membershipId = membershipId ?? Guid.NewGuid();
            _role = role;
            _canManage = canManage;
        }

        public Task<PermissionEvaluationResult> EvaluateAsync(
            PermissionKey? permission,
            Guid? expectedTenantId = null,
            CancellationToken cancellationToken = default)
        {
            if (permission == PermissionCatalog.Tenant.FacilitiesManage && !_canManage)
            {
                return Task.FromResult(PermissionEvaluationResult.DenyTenant("Denied", permission, _tenantId));
            }

            return Task.FromResult(PermissionEvaluationResult.AllowTenant(_userId, _tenantId, _membershipId, _role, permission ?? PermissionCatalog.Tenant.FacilitiesRead));
        }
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
        var adminEval = new StubEvaluator(tenant.Id, userId, TenantMembershipRole.Administrator, true);
        var svc = new FacilityService(db, adminEval, new SiteAccessEvaluator(db, adminEval, TimeProvider.System), TimeProvider.System, NullLogger<FacilityService>.Instance);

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
        var memberEval = new StubEvaluator(tenant.Id, userId, TenantMembershipRole.Member, false);
        var memberSvc = new FacilityService(db, memberEval, new SiteAccessEvaluator(db, memberEval, TimeProvider.System), TimeProvider.System, NullLogger<FacilityService>.Instance);
        var memberCreate = await memberSvc.CreateSiteAsync(new CreateSiteRequest("hq-02", "Denied"));
        Assert.False(memberCreate.IsSuccess);
        Assert.Equal(403, memberCreate.StatusCode);

        // Cross-tenant lookup returns 404
        var otherAccessor = new TenantContextAccessor();
        otherAccessor.SetContext(new TenantContext(tenantOther.Id, tenantOther.Slug, tenantOther.DisplayName, userId, Guid.NewGuid(), TenantMembershipRole.Owner, TenantMembershipStatus.Active, now));
        using var otherDb = CreateDbContext(otherAccessor);
        var otherEval = new StubEvaluator(tenantOther.Id, userId, TenantMembershipRole.Owner, true);
        var otherSvc = new FacilityService(otherDb, otherEval, new SiteAccessEvaluator(otherDb, otherEval, TimeProvider.System), TimeProvider.System, NullLogger<FacilityService>.Instance);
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
            var ownerEval = new StubEvaluator(tenant.Id, userId, TenantMembershipRole.Owner, true);
            var svc = new FacilityService(dbSeed, ownerEval, new SiteAccessEvaluator(dbSeed, ownerEval, TimeProvider.System), TimeProvider.System, NullLogger<FacilityService>.Instance);
            var siteRes = await svc.CreateSiteAsync(new CreateSiteRequest("conc-01", "Concurrent Site"));
            siteId = siteRes.Data!.Id;
            siteVersion = siteRes.Data.Version;
        }

        using var db1 = CreateDbContext(accessor);
        using var db2 = CreateDbContext(accessor);
        var eval1 = new StubEvaluator(tenant.Id, userId, TenantMembershipRole.Owner, true);
        var eval2 = new StubEvaluator(tenant.Id, userId, TenantMembershipRole.Owner, true);
        var svc1 = new FacilityService(db1, eval1, new SiteAccessEvaluator(db1, eval1, TimeProvider.System), TimeProvider.System, NullLogger<FacilityService>.Instance);
        var svc2 = new FacilityService(db2, eval2, new SiteAccessEvaluator(db2, eval2, TimeProvider.System), TimeProvider.System, NullLogger<FacilityService>.Instance);

        var t1 = svc1.ArchiveSiteAsync(siteId, siteVersion);
        var t2 = svc2.CreateBuildingAsync(new CreateBuildingRequest(siteId, "b-1", "Building 1"));
        var results = await Task.WhenAll(t1.ContinueWith(x => x.Result.IsSuccess), t2.ContinueWith(x => x.Result.IsSuccess));

        // Exactly one succeeds: either archive ran first (create fails PARENT_ARCHIVED) or create ran first (archive fails ACTIVE_CHILDREN_EXIST)
        Assert.Equal(1, results.Count(ok => ok));
    }

    [Fact]
    public async Task SiteScopedMember_FacilitiesReadHierarchyAndMutations_EnforcesSiteAuthorization()
    {
        var now = DateTime.UtcNow;
        var tenant = Tenant.Create("fac-site-acl", "Site ACL Fac Org", TenantStatus.Active);
        var ownerUser = MaintenX.Api.Domain.Identity.UserAccount.Create("fac-owner@example.com", "Fac Owner", "hash", now);
        var memberUser = MaintenX.Api.Domain.Identity.UserAccount.Create("fac-member@example.com", "Fac Member", "hash", now);
        var ownerMembership = TenantMembership.Create(tenant.Id, ownerUser.Id, TenantMembershipRole.Owner, now, now);
        var memberMembership = TenantMembership.Create(tenant.Id, memberUser.Id, TenantMembershipRole.Member, now, now);

        using (var seedDb = CreateDbContext())
        {
            seedDb.Tenants.Add(tenant);
            seedDb.Users.AddRange(ownerUser, memberUser);
            seedDb.TenantMemberships.AddRange(ownerMembership, memberMembership);
            await seedDb.SaveChangesAsync();
        }

        var ownerAccessor = new TenantContextAccessor();
        ownerAccessor.SetContext(new TenantContext(tenant.Id, tenant.Slug, tenant.DisplayName, ownerUser.Id, ownerMembership.Id, TenantMembershipRole.Owner, TenantMembershipStatus.Active, now));
        using var ownerDb = CreateDbContext(ownerAccessor);
        var ownerEval = new StubEvaluator(tenant.Id, ownerUser.Id, TenantMembershipRole.Owner, true, ownerMembership.Id);
        var ownerSvc = new FacilityService(ownerDb, ownerEval, new SiteAccessEvaluator(ownerDb, ownerEval, TimeProvider.System), TimeProvider.System, NullLogger<FacilityService>.Instance);

        var site1 = (await ownerSvc.CreateSiteAsync(new CreateSiteRequest("S1", "Site One"))).Data!;
        var bld1 = (await ownerSvc.CreateBuildingAsync(new CreateBuildingRequest(site1.Id, "B1", "Building One"))).Data!;
        var flr1 = (await ownerSvc.CreateFloorAsync(new CreateFloorRequest(bld1.Id, 1, "F1", "Floor One"))).Data!;
        var unit1 = (await ownerSvc.CreateUnitAsync(new CreateFacilityUnitRequest(flr1.Id, "U1", "Unit One", "Room"))).Data!;

        var site2 = (await ownerSvc.CreateSiteAsync(new CreateSiteRequest("S2", "Site Two"))).Data!;
        var bld2 = (await ownerSvc.CreateBuildingAsync(new CreateBuildingRequest(site2.Id, "B2", "Building Two"))).Data!;
        var flr2 = (await ownerSvc.CreateFloorAsync(new CreateFloorRequest(bld2.Id, 1, "F2", "Floor Two"))).Data!;
        var unit2 = (await ownerSvc.CreateUnitAsync(new CreateFacilityUnitRequest(flr2.Id, "U2", "Unit Two", "Room"))).Data!;

        var assignment = MaintenX.Api.Domain.WorkOrders.UserSiteAssignment.Create(
            tenant.Id, memberUser.Id, memberMembership.Id, site1.Id, ownerUser.Id, now);
        using (var assignDb = CreateDbContext(ownerAccessor))
        {
            assignDb.UserSiteAssignments.Add(assignment);
            await assignDb.SaveChangesAsync();
        }

        var memberAccessor = new TenantContextAccessor();
        memberAccessor.SetContext(new TenantContext(tenant.Id, tenant.Slug, tenant.DisplayName, memberUser.Id, memberMembership.Id, TenantMembershipRole.Member, TenantMembershipStatus.Active, now));
        using var memberDb = CreateDbContext(memberAccessor);
        // Grant FacilitiesManage in stub to prove site authorization still blocks cross-site mutations
        var memberEval = new StubEvaluator(tenant.Id, memberUser.Id, TenantMembershipRole.Member, true, memberMembership.Id);
        var memberSvc = new FacilityService(memberDb, memberEval, new SiteAccessEvaluator(memberDb, memberEval, TimeProvider.System), TimeProvider.System, NullLogger<FacilityService>.Instance);

        // Lists return only Site 1 resources with accurate pre-pagination total
        var sitesPage = await memberSvc.ListSitesAsync(new FacilityQueryParameters());
        Assert.True(sitesPage.IsSuccess);
        Assert.Equal(1, sitesPage.Data!.TotalCount);
        Assert.Single(sitesPage.Data.Items);
        Assert.Equal(site1.Id, sitesPage.Data.Items[0].Id);

        var bldsPage = await memberSvc.ListBuildingsAsync(new FacilityQueryParameters());
        Assert.True(bldsPage.IsSuccess);
        Assert.Equal(1, bldsPage.Data!.TotalCount);
        Assert.Equal(bld1.Id, bldsPage.Data.Items[0].Id);

        var flrsPage = await memberSvc.ListFloorsAsync(new FacilityQueryParameters());
        Assert.True(flrsPage.IsSuccess);
        Assert.Equal(1, flrsPage.Data!.TotalCount);
        Assert.Equal(flr1.Id, flrsPage.Data.Items[0].Id);

        var unitsPage = await memberSvc.ListUnitsAsync(new FacilityQueryParameters());
        Assert.True(unitsPage.IsSuccess);
        Assert.Equal(1, unitsPage.Data!.TotalCount);
        Assert.Equal(unit1.Id, unitsPage.Data.Items[0].Id);

        // Authorized site reads succeed
        Assert.True((await memberSvc.GetSiteAsync(site1.Id)).IsSuccess);
        Assert.True((await memberSvc.GetSiteHierarchyAsync(site1.Id)).IsSuccess);
        Assert.True((await memberSvc.GetBuildingAsync(bld1.Id)).IsSuccess);
        Assert.True((await memberSvc.GetFloorAsync(flr1.Id)).IsSuccess);
        Assert.True((await memberSvc.GetUnitAsync(unit1.Id)).IsSuccess);

        // Cross-site reads & nested hierarchy lookups fail with 403 SITE_ACCESS_DENIED
        var crossSite = await memberSvc.GetSiteAsync(site2.Id);
        Assert.Equal(403, crossSite.StatusCode);
        Assert.Equal("SITE_ACCESS_DENIED", crossSite.ErrorCode);

        var crossHierarchy = await memberSvc.GetSiteHierarchyAsync(site2.Id);
        Assert.Equal(403, crossHierarchy.StatusCode);

        var crossBld = await memberSvc.GetBuildingAsync(bld2.Id);
        Assert.Equal(403, crossBld.StatusCode);

        var crossFlr = await memberSvc.GetFloorAsync(flr2.Id);
        Assert.Equal(403, crossFlr.StatusCode);

        var crossUnit = await memberSvc.GetUnitAsync(unit2.Id);
        Assert.Equal(403, crossUnit.StatusCode);

        // Site-scoped member cannot create top-level site or mutate Site 2 hierarchy
        var createTopSite = await memberSvc.CreateSiteAsync(new CreateSiteRequest("S3", "Unauthorized Site"));
        Assert.Equal(403, createTopSite.StatusCode);

        var createBld2 = await memberSvc.CreateBuildingAsync(new CreateBuildingRequest(site2.Id, "B2X", "Denied"));
        Assert.Equal(403, createBld2.StatusCode);

        var createFlr2 = await memberSvc.CreateFloorAsync(new CreateFloorRequest(bld2.Id, 2, "F2X", "Denied"));
        Assert.Equal(403, createFlr2.StatusCode);

        var createUnit2 = await memberSvc.CreateUnitAsync(new CreateFacilityUnitRequest(flr2.Id, "U2X", "Denied", "Room"));
        Assert.Equal(403, createUnit2.StatusCode);

        var updateSite2 = await memberSvc.UpdateSiteAsync(site2.Id, new UpdateSiteRequest("Hack", null, null, null, null, null, null, null, null, null, null, site2.Version));
        Assert.Equal(403, updateSite2.StatusCode);

        var archiveUnit2 = await memberSvc.ArchiveUnitAsync(unit2.Id, unit2.Version);
        Assert.Equal(403, archiveUnit2.StatusCode);

        // Revoke Site 1 assignment -> immediate access loss
        using (var revokeDb = CreateDbContext(ownerAccessor))
        {
            var tracked = await revokeDb.UserSiteAssignments.FirstAsync(a => a.Id == assignment.Id);
            tracked.Revoke(now.AddMinutes(1));
            await revokeDb.SaveChangesAsync();
        }

        var revokedList = await memberSvc.ListSitesAsync(new FacilityQueryParameters());
        Assert.True(revokedList.IsSuccess);
        Assert.Equal(0, revokedList.Data!.TotalCount);
        Assert.Empty(revokedList.Data.Items);

        var revokedGet = await memberSvc.GetSiteAsync(site1.Id);
        Assert.Equal(403, revokedGet.StatusCode);
    }
}

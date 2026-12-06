namespace MaintenX.IntegrationTests;

using MaintenX.Api.Application.Assets.Contracts;
using MaintenX.Api.Application.Assets.Services;
using MaintenX.Api.Application.Authorization.Contracts;
using MaintenX.Api.Application.Authorization.Services;
using MaintenX.Api.Application.Facilities.Contracts;
using MaintenX.Api.Application.Facilities.Services;
using MaintenX.Api.Application.Tenancy.Context;
using MaintenX.Api.Application.WorkOrders.Contracts;
using MaintenX.Api.Application.WorkOrders.Services;
using MaintenX.Api.Domain.Assets;
using MaintenX.Api.Domain.Auth;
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

    private sealed class StubEvaluator(Guid tenantId, Guid userId, TenantMembershipRole role, Guid? membershipId = null, bool forceManage = false) : ITenantPermissionEvaluator
    {
        public Task<PermissionEvaluationResult> EvaluateAsync(
            PermissionKey? requiredPermission,
            Guid? targetTenantId = null,
            CancellationToken cancellationToken = default)
        {
            var allowed = forceManage || (requiredPermission is not null && TenantRolePermissionMap.HasPermission(role, requiredPermission));
            return Task.FromResult(allowed
                ? PermissionEvaluationResult.AllowTenant(userId, tenantId, membershipId ?? Guid.NewGuid(), role, requiredPermission!)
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
        var siteAccess = new SiteAccessEvaluator(db, ownerEval, TimeProvider.System);
        var facSvc = new FacilityService(db, ownerEval, siteAccess, TimeProvider.System, NullLogger<FacilityService>.Instance);
        var astSvc = new AssetService(db, ownerEval, siteAccess, TimeProvider.System, NullLogger<AssetService>.Instance);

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

    [Fact]
    public async Task SiteScopedMember_AssetsReadMoveAndMutations_EnforcesSiteAuthorization()
    {
        var now = DateTime.UtcNow;
        var tenant = Tenant.Create("ast-site-acl", "Asset Site ACL Org", TenantStatus.Active);
        var ownerUser = User.Create("ast-owner@example.com", "hash", UserStatus.Active, now);
        var memberUser = User.Create("ast-member@example.com", "hash", UserStatus.Active, now);
        var ownerMembership = TenantMembership.Create(tenant.Id, ownerUser.Id, TenantMembershipRole.Owner, TenantMembershipStatus.Active);
        var memberMembership = TenantMembership.Create(tenant.Id, memberUser.Id, TenantMembershipRole.Member, TenantMembershipStatus.Active);

        using (var seed = CreateDbContext())
        {
            seed.Tenants.Add(tenant);
            seed.Users.AddRange(ownerUser, memberUser);
            using (var bypass = seed.CreatePrivilegedTenantBypassScope("Seed asset ACL test memberships"))
            {
                seed.TenantMemberships.AddRange(ownerMembership, memberMembership);
                await seed.SaveChangesAsync();
            }
        }

        var ownerAccessor = new TenantContextAccessor();
        ownerAccessor.SetContext(new TenantContext(tenant.Id, tenant.Slug, tenant.DisplayName, ownerUser.Id, ownerMembership.Id, TenantMembershipRole.Owner, TenantMembershipStatus.Active, now));
        using var ownerDb = CreateDbContext(ownerAccessor);
        var ownerEval = new StubEvaluator(tenant.Id, ownerUser.Id, TenantMembershipRole.Owner, ownerMembership.Id);
        var ownerSiteAccess = new SiteAccessEvaluator(ownerDb, ownerEval, TimeProvider.System);
        var facSvc = new FacilityService(ownerDb, ownerEval, ownerSiteAccess, TimeProvider.System, NullLogger<FacilityService>.Instance);
        var ownerAstSvc = new AssetService(ownerDb, ownerEval, ownerSiteAccess, TimeProvider.System, NullLogger<AssetService>.Instance);

        var site1 = (await facSvc.CreateSiteAsync(new CreateSiteRequest("S1", "Site 1"))).Data!;
        var site2 = (await facSvc.CreateSiteAsync(new CreateSiteRequest("S2", "Site 2"))).Data!;
        var cat = (await ownerAstSvc.CreateCategoryAsync(new CreateAssetCategoryRequest("PUMP", "Pumps"))).Data!;

        var asset1 = (await ownerAstSvc.CreateAssetAsync(new CreateAssetRequest(cat.Id, "PMP-01", "Pump 1", site1.Id))).Data!;
        var asset2 = (await ownerAstSvc.CreateAssetAsync(new CreateAssetRequest(cat.Id, "PMP-02", "Pump 2", site2.Id))).Data!;

        var grant = await ownerSiteAccess.GrantSiteAssignmentAsync(new GrantSiteAssignmentRequest(memberMembership.Id, site1.Id));
        Assert.True(grant.IsSuccess, grant.ErrorMessage);

        var memberAccessor = new TenantContextAccessor();
        memberAccessor.SetContext(new TenantContext(tenant.Id, tenant.Slug, tenant.DisplayName, memberUser.Id, memberMembership.Id, TenantMembershipRole.Member, TenantMembershipStatus.Active, now));
        using var memberDb = CreateDbContext(memberAccessor);
        var memberEval = new StubEvaluator(tenant.Id, memberUser.Id, TenantMembershipRole.Member, memberMembership.Id, forceManage: true);
        var memberAstSvc = new AssetService(memberDb, memberEval, new SiteAccessEvaluator(memberDb, memberEval, TimeProvider.System), TimeProvider.System, NullLogger<AssetService>.Instance);

        // Tenant-wide category metadata remains readable
        var cats = await memberAstSvc.ListCategoriesAsync(new AssetCategoryQueryParameters());
        Assert.True(cats.IsSuccess);
        Assert.Single(cats.Data!.Items);

        // Asset list is filtered to Site 1 before pagination
        var list = await memberAstSvc.ListAssetsAsync(new AssetQueryParameters());
        Assert.True(list.IsSuccess);
        Assert.Equal(1, list.Data!.TotalCount);
        Assert.Single(list.Data.Items);
        Assert.Equal(asset1.Id, list.Data.Items[0].Id);

        // Site 1 asset reads succeed
        Assert.True((await memberAstSvc.GetAssetAsync(asset1.Id)).IsSuccess);
        Assert.True((await memberAstSvc.GetAssetByTagAsync(asset1.AssetTag)).IsSuccess);
        Assert.True((await memberAstSvc.ListAssetHistoryAsync(asset1.Id)).IsSuccess);

        // Site 2 asset reads fail with 403 SITE_ACCESS_DENIED
        var crossGet = await memberAstSvc.GetAssetAsync(asset2.Id);
        Assert.Equal(AssetOperationErrorKind.Forbidden, crossGet.ErrorKind);
        Assert.Equal("SITE_ACCESS_DENIED", crossGet.ErrorCode);

        var crossTag = await memberAstSvc.GetAssetByTagAsync(asset2.AssetTag);
        Assert.Equal(AssetOperationErrorKind.Forbidden, crossTag.ErrorKind);

        var crossHistory = await memberAstSvc.ListAssetHistoryAsync(asset2.Id);
        Assert.Equal(AssetOperationErrorKind.Forbidden, crossHistory.ErrorKind);

        // Cross-site create, update, status, archive, and move (source or destination unauthorized) fail with 403
        var createOnSite2 = await memberAstSvc.CreateAssetAsync(new CreateAssetRequest(cat.Id, "PMP-99", "Denied", site2.Id));
        Assert.Equal(AssetOperationErrorKind.Forbidden, createOnSite2.ErrorKind);

        var updateSite2 = await memberAstSvc.UpdateAssetAsync(asset2.Id, new UpdateAssetRequest(cat.Id, "Hack", asset2.Version));
        Assert.Equal(AssetOperationErrorKind.Forbidden, updateSite2.ErrorKind);

        var statusSite2 = await memberAstSvc.ChangeAssetStatusAsync(asset2.Id, new ChangeAssetStatusRequest(AssetStatus.OutOfService, asset2.Version, "Hack"));
        Assert.Equal(AssetOperationErrorKind.Forbidden, statusSite2.ErrorKind);

        var moveOut = await memberAstSvc.MoveAssetLocationAsync(asset1.Id, new MoveAssetLocationRequest(site2.Id, null, null, null, asset1.Version, "Exfiltrate"));
        Assert.Equal(AssetOperationErrorKind.Forbidden, moveOut.ErrorKind);

        var moveIn = await memberAstSvc.MoveAssetLocationAsync(asset2.Id, new MoveAssetLocationRequest(site1.Id, null, null, null, asset2.Version, "Steal"));
        Assert.Equal(AssetOperationErrorKind.Forbidden, moveIn.ErrorKind);

        var archiveSite2 = await memberAstSvc.ArchiveAssetAsync(asset2.Id, new AssetLifecycleActionRequest(asset2.Version, "Hack"));
        Assert.Equal(AssetOperationErrorKind.Forbidden, archiveSite2.ErrorKind);

        // Revoking Site 1 assignment immediately blocks access to Asset 1
        var revoke = await ownerSiteAccess.RevokeSiteAssignmentAsync(grant.Data!.Id);
        Assert.True(revoke.IsSuccess, revoke.ErrorMessage);

        var revokedList = await memberAstSvc.ListAssetsAsync(new AssetQueryParameters());
        Assert.True(revokedList.IsSuccess);
        Assert.Equal(0, revokedList.Data!.TotalCount);
        Assert.Empty(revokedList.Data.Items);

        var revokedGet = await memberAstSvc.GetAssetAsync(asset1.Id);
        Assert.Equal(AssetOperationErrorKind.Forbidden, revokedGet.ErrorKind);
    }
}

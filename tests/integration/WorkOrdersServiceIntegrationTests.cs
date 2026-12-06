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
using MaintenX.Api.Domain.Auth;
using MaintenX.Api.Domain.Authorization;
using MaintenX.Api.Domain.Tenants;
using MaintenX.Api.Domain.WorkOrders;
using MaintenX.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

public sealed class WorkOrdersServiceIntegrationTests : IAsyncLifetime
{
    private readonly IConfiguration _configuration;
    private readonly string _adminConnectionString;
    private readonly string _testConnectionString;
    private string _databaseName = string.Empty;
    private string _isolatedConnectionString = string.Empty;

    public WorkOrdersServiceIntegrationTests()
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

    private sealed class StubEvaluator(Guid tenantId, Guid userId, Guid membershipId, TenantMembershipRole role) : ITenantPermissionEvaluator
    {
        public Task<PermissionEvaluationResult> EvaluateAsync(
            PermissionKey? permission,
            Guid? expectedTenantId = null,
            CancellationToken cancellationToken = default)
        {
            var allowed = permission is not null && TenantRolePermissionMap.HasPermission(role, permission);
            return Task.FromResult(allowed
                ? PermissionEvaluationResult.AllowTenant(userId, tenantId, membershipId, role, permission!)
                : PermissionEvaluationResult.DenyTenant("Denied", permission, tenantId));
        }
    }

    [Fact]
    public async Task WorkOrderLifecycle_Idempotency_SiteAccess_AndArchiveGuards_WorkEndToEnd()
    {
        var now = DateTime.UtcNow;
        var tenant = Tenant.Create("wo-svc", "WO Service Org", TenantStatus.Active);
        var ownerUser = User.Create("owner@wosvc.test", "hash", UserStatus.Active, now);
        var techUser = User.Create("tech@wosvc.test", "hash", UserStatus.Active, now);
        var ownerMembership = TenantMembership.Create(tenant.Id, ownerUser.Id, TenantMembershipRole.Owner, TenantMembershipStatus.Active);
        var techMembership = TenantMembership.Create(tenant.Id, techUser.Id, TenantMembershipRole.Member, TenantMembershipStatus.Active);

        using (var seed = CreateDbContext())
        {
            seed.Users.AddRange(ownerUser, techUser);
            seed.Tenants.Add(tenant);
            using (var bypass = seed.CreatePrivilegedTenantBypassScope("Seed memberships"))
            {
                seed.TenantMemberships.AddRange(ownerMembership, techMembership);
                await seed.SaveChangesAsync();
            }
        }

        var accessor = new TenantContextAccessor();
        accessor.SetContext(new TenantContext(tenant.Id, tenant.Slug, tenant.DisplayName, ownerUser.Id, ownerMembership.Id, TenantMembershipRole.Owner, TenantMembershipStatus.Active, now));

        using var db = CreateDbContext(accessor);
        var ownerEval = new StubEvaluator(tenant.Id, ownerUser.Id, ownerMembership.Id, TenantMembershipRole.Owner);
        var techEval = new StubEvaluator(tenant.Id, techUser.Id, techMembership.Id, TenantMembershipRole.Member);

        var siteAccess = new SiteAccessEvaluator(db, ownerEval, TimeProvider.System);
        var facSvc = new FacilityService(db, ownerEval, siteAccess, TimeProvider.System, NullLogger<FacilityService>.Instance);
        var astSvc = new AssetService(db, ownerEval, siteAccess, TimeProvider.System, NullLogger<AssetService>.Instance);
        var ownerWoSvc = new WorkOrderService(db, ownerEval, siteAccess, TimeProvider.System, NullLogger<WorkOrderService>.Instance);
        var techWoSvc = new WorkOrderService(db, techEval, siteAccess, TimeProvider.System, NullLogger<WorkOrderService>.Instance);

        var site = (await facSvc.CreateSiteAsync(new CreateSiteRequest("HQ", "Headquarters"))).Data!;
        var cat = (await astSvc.CreateCategoryAsync(new CreateAssetCategoryRequest("HVAC", "HVAC"))).Data!;
        var asset = (await astSvc.CreateAssetAsync(new CreateAssetRequest(cat.Id, "AHU-10", "Air Handler", site.Id))).Data!;

        // Create work order with idempotency key
        var createReq = new CreateWorkOrderRequest("No cooling", "AHU-10 warm air", WorkOrderCategory.Hvac, WorkOrderPriority.High, site.Id, AssetId: asset.Id, IdempotencyKey: "wo-idem-1");
        var created = await ownerWoSvc.CreateWorkOrderAsync(createReq);
        Assert.True(created.IsSuccess);
        Assert.Equal("WO-000001", created.Data!.ReferenceNumber);

        // Idempotent replay returns exact same work order
        var replay = await ownerWoSvc.CreateWorkOrderAsync(createReq);
        Assert.True(replay.IsSuccess);
        Assert.Equal(created.Data.Id, replay.Data!.Id);

        // Asset cannot be archived while work order is active
        var assetArchBlocked = await astSvc.ArchiveAssetAsync(asset.Id, new AssetLifecycleActionRequest(asset.Version, "Retire"));
        Assert.Equal(AssetOperationErrorKind.Conflict, assetArchBlocked.ErrorKind);
        Assert.Equal("ACTIVE_WORK_ORDERS_EXIST", assetArchBlocked.ErrorCode);

        // Cannot assign tech without site access
        var assignBlocked = await ownerWoSvc.AssignWorkOrderAsync(created.Data.Id, new AssignWorkOrderRequest(techUser.Id, created.Data.Version));
        Assert.Equal(WorkOrderOperationErrorKind.Forbidden, assignBlocked.ErrorKind);

        // Grant site access -> assign -> tech starts & submits resolution -> owner verifies & closes
        var grant = await siteAccess.GrantSiteAssignmentAsync(new GrantSiteAssignmentRequest(techMembership.Id, site.Id));
        Assert.True(grant.IsSuccess);

        var assigned = await ownerWoSvc.AssignWorkOrderAsync(created.Data.Id, new AssignWorkOrderRequest(techUser.Id, created.Data.Version, "Dispatch tech"));
        Assert.True(assigned.IsSuccess);

        var started = await techWoSvc.StartWorkAsync(created.Data.Id, new WorkOrderActionVersionRequest(assigned.Data!.Version));
        Assert.True(started.IsSuccess);

        var resolved = await techWoSvc.SubmitResolutionAsync(created.Data.Id, new SubmitWorkOrderResolutionRequest("Cleaned coils", 60, 100m, 25m, started.Data!.Version));
        Assert.True(resolved.IsSuccess);

        // Tech cannot verify (lacks WorkOrdersVerify)
        var techVerify = await techWoSvc.VerifyAndCloseAsync(created.Data.Id, new VerifyWorkOrderRequest(resolved.Data!.Version));
        Assert.Equal(WorkOrderOperationErrorKind.Forbidden, techVerify.ErrorKind);

        // Owner verifies & closes
        var closed = await ownerWoSvc.VerifyAndCloseAsync(created.Data.Id, new VerifyWorkOrderRequest(resolved.Data.Version, "Verified"));
        Assert.True(closed.IsSuccess);
        Assert.Equal("Closed", closed.Data!.Status);

        // Now asset can be archived
        var assetArchOk = await astSvc.ArchiveAssetAsync(asset.Id, new AssetLifecycleActionRequest(asset.Version, "Replaced"));
        Assert.True(assetArchOk.IsSuccess);

        var history = await ownerWoSvc.ListWorkOrderHistoryAsync(created.Data.Id);
        Assert.True(history.IsSuccess);
        Assert.Equal(5, history.Data!.TotalCount);
    }
}

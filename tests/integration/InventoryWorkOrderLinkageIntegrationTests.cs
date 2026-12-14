namespace MaintenX.IntegrationTests;

using MaintenX.Api.Application.Authorization.Contracts;
using MaintenX.Api.Application.Authorization.Services;
using MaintenX.Api.Application.Facilities.Contracts;
using MaintenX.Api.Application.Facilities.Services;
using MaintenX.Api.Application.Inventory.Contracts;
using MaintenX.Api.Application.Inventory.Services;
using MaintenX.Api.Application.Tenancy.Context;
using MaintenX.Api.Application.WorkOrders.Contracts;
using MaintenX.Api.Application.WorkOrders.Services;
using MaintenX.Api.Domain.Auth;
using MaintenX.Api.Domain.Authorization;
using MaintenX.Api.Domain.Inventory;
using MaintenX.Api.Domain.Tenants;
using MaintenX.Api.Domain.WorkOrders;
using MaintenX.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

public sealed class InventoryWorkOrderLinkageIntegrationTests : IAsyncLifetime
{
    private readonly IConfiguration _configuration;
    private readonly string _adminConnectionString;
    private readonly string _testConnectionString;
    private string _databaseName = string.Empty;
    private string _isolatedConnectionString = string.Empty;

    public InventoryWorkOrderLinkageIntegrationTests()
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
                var opts = new DbContextOptionsBuilder<MaintenXDbContext>().UseNpgsql(conn).Options;
                await using var db = new MaintenXDbContext(opts);
                await db.Database.MigrateAsync();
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
    public async Task Reserve_Consume_ConcurrentCompetition_And_CancelAutoRelease_AreConsistent()
    {
        var now = new DateTime(2026, 12, 14, 12, 0, 0, DateTimeKind.Utc);
        var tenant = Tenant.Create("inv-wo", "Inv WO Corp", TenantStatus.Active);
        var owner = User.Create("owner-wo@example.com", "hash", UserStatus.Active, now);
        var member = User.Create("member-wo@example.com", "hash", UserStatus.Active, now);
        var ownerM = TenantMembership.Create(tenant.Id, owner.Id, TenantMembershipRole.Owner, TenantMembershipStatus.Active);
        var memberM = TenantMembership.Create(tenant.Id, member.Id, TenantMembershipRole.Member, TenantMembershipStatus.Active);

        await using (var seed = CreateDbContext())
        {
            seed.Tenants.Add(tenant);
            seed.Users.AddRange(owner, member);
            using (seed.CreatePrivilegedTenantBypassScope("Seed inventory wo test"))
            {
                seed.TenantMemberships.AddRange(ownerM, memberM);
                await seed.SaveChangesAsync();
            }
        }

        var accOwner = new TenantContextAccessor();
        accOwner.SetContext(new TenantContext(tenant.Id, tenant.Slug, tenant.DisplayName, owner.Id, ownerM.Id, TenantMembershipRole.Owner, TenantMembershipStatus.Active, now));
        await using var dbOwner = CreateDbContext(accOwner);
        var evalOwner = new StubEvaluator(tenant.Id, owner.Id, ownerM.Id, TenantMembershipRole.Owner);
        var siteAccessOwner = new SiteAccessEvaluator(dbOwner, evalOwner, TimeProvider.System);
        var facOwner = new FacilityService(dbOwner, evalOwner, siteAccessOwner, TimeProvider.System, NullLogger<FacilityService>.Instance);
        var invOwner = new InventoryService(dbOwner, evalOwner, siteAccessOwner, TimeProvider.System);
        var woInvOwner = new WorkOrderInventoryService(dbOwner, evalOwner, siteAccessOwner, TimeProvider.System);
        var woOwner = new WorkOrderService(dbOwner, evalOwner, siteAccessOwner, TimeProvider.System, NullLogger<WorkOrderService>.Instance, workOrderInventoryService: woInvOwner);

        var site1 = (await facOwner.CreateSiteAsync(new CreateSiteRequest("S-1", "Site 1", null, null, null, null, null))).Data!.Id;
        var part = (await invOwner.CreatePartAsync(new CreateSparePartRequest("SEAL-100", "Mechanical Seal", null, "EA", 25m, 2m))).Data!;
        var store = (await invOwner.CreateStoreAsync(new CreateInventoryStoreRequest(site1, "ST-1", "Main Store", null))).Data!;
        await invOwner.ReceiveStockAsync(new ReceiveStockRequest(store.Id, part.Id, 10m, null, "rcv-init", "Initial"));

        var wo1 = (await woOwner.CreateWorkOrderAsync(new CreateWorkOrderRequest("Seal leak", "Replace seal", WorkOrderCategory.Mechanical, WorkOrderPriority.High, site1, null, null, null, null, null, null, "wo-1"))).Data!;
        var wo2 = (await woOwner.CreateWorkOrderAsync(new CreateWorkOrderRequest("Pump 2", "Inspect seal", WorkOrderCategory.Mechanical, WorkOrderPriority.Medium, site1, null, null, null, null, null, null, "wo-2"))).Data!;
        var wo3 = (await woOwner.CreateWorkOrderAsync(new CreateWorkOrderRequest("Pump 3", "Inspect seal", WorkOrderCategory.Mechanical, WorkOrderPriority.Medium, site1, null, null, null, null, null, null, "wo-3"))).Data!;

        // 1. Reserve 6 units on wo1 (available becomes 4)
        var res1 = await woInvOwner.ReservePartForWorkOrderAsync(wo1.Id, new ReserveWorkOrderPartRequest(store.Id, part.Id, 6m));
        Assert.True(res1.IsSuccess);
        Assert.Equal(6m, res1.Data!.RemainingQuantity);

        // 2. Concurrent competing reservations of 3 units each when only 4 available -> 1 succeeds, 1 Conflict
        await using var dbOwner2 = CreateDbContext(accOwner);
        var evalOwner2 = new StubEvaluator(tenant.Id, owner.Id, ownerM.Id, TenantMembershipRole.Owner);
        var woInvOwner2 = new WorkOrderInventoryService(dbOwner2, evalOwner2, new SiteAccessEvaluator(dbOwner2, evalOwner2, TimeProvider.System), TimeProvider.System);

        var compResults = await Task.WhenAll(
            woInvOwner.ReservePartForWorkOrderAsync(wo2.Id, new ReserveWorkOrderPartRequest(store.Id, part.Id, 3m)),
            woInvOwner2.ReservePartForWorkOrderAsync(wo3.Id, new ReserveWorkOrderPartRequest(store.Id, part.Id, 3m)));

        Assert.Single(compResults, r => r.IsSuccess);
        Assert.Single(compResults, r => !r.IsSuccess && r.ErrorKind == InventoryOperationErrorKind.Conflict);

        // 3. Consume 2 units on wo1 + idempotent replay -> PartsCost = 50m
        var cons1 = await woInvOwner.ConsumeReservedPartAsync(wo1.Id, res1.Data.Id, new ConsumeWorkOrderPartRequest(2m, "cons-wo1-1", "Installed 2 seals"));
        var consDup = await woInvOwner.ConsumeReservedPartAsync(wo1.Id, res1.Data.Id, new ConsumeWorkOrderPartRequest(2m, "cons-wo1-1", "Retry"));
        Assert.True(cons1.IsSuccess);
        Assert.True(consDup.IsSuccess);
        Assert.Equal(2m, cons1.Data!.ConsumedQuantity);
        Assert.Equal(4m, cons1.Data.RemainingQuantity);

        var wo1AfterConsume = await dbOwner.WorkOrders.AsNoTracking().SingleAsync(w => w.Id == wo1.Id);
        Assert.Equal(50m, wo1AfterConsume.PartsCost);

        // 4. Cancel wo1 -> atomically releases remaining 4 reserved units back to AvailableQuantity
        var cancelRes = await woOwner.CancelWorkOrderAsync(wo1.Id, new WorkOrderReasonRequest(wo1AfterConsume.Version, "Deferred"));
        Assert.True(cancelRes.IsSuccess);

        var balAfterCancel = (await invOwner.ListBalancesAsync(store.Id, part.Id)).Data!.Items.Single();
        Assert.Equal(8m, balAfterCancel.OnHandQuantity);    // 10 - 2 consumed
        Assert.Equal(3m, balAfterCancel.ReservedQuantity);  // only the winning wo2/wo3 reservation remains
        Assert.Equal(5m, balAfterCancel.AvailableQuantity); // 8 - 3 = 5

        // 5. Member without site access to site1 is denied
        var accMember = new TenantContextAccessor();
        accMember.SetContext(new TenantContext(tenant.Id, tenant.Slug, tenant.DisplayName, member.Id, memberM.Id, TenantMembershipRole.Member, TenantMembershipStatus.Active, now));
        await using var dbMember = CreateDbContext(accMember);
        var evalMember = new StubEvaluator(tenant.Id, member.Id, memberM.Id, TenantMembershipRole.Member);
        var woInvMember = new WorkOrderInventoryService(dbMember, evalMember, new SiteAccessEvaluator(dbMember, evalMember, TimeProvider.System), TimeProvider.System);

        var deniedList = await woInvMember.ListWorkOrderReservationsAsync(wo1.Id);
        Assert.False(deniedList.IsSuccess);
        Assert.Equal(InventoryOperationErrorKind.Forbidden, deniedList.ErrorKind);
    }
}

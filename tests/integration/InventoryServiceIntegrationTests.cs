namespace MaintenX.IntegrationTests;

using MaintenX.Api.Application.Authorization.Contracts;
using MaintenX.Api.Application.Authorization.Services;
using MaintenX.Api.Application.Facilities.Contracts;
using MaintenX.Api.Application.Facilities.Services;
using MaintenX.Api.Application.Inventory.Contracts;
using MaintenX.Api.Application.Inventory.Services;
using MaintenX.Api.Application.Tenancy.Context;
using MaintenX.Api.Application.WorkOrders.Services;
using MaintenX.Api.Domain.Auth;
using MaintenX.Api.Domain.Authorization;
using MaintenX.Api.Domain.Inventory;
using MaintenX.Api.Domain.Tenants;
using MaintenX.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

public sealed class InventoryServiceIntegrationTests : IAsyncLifetime
{
    private readonly IConfiguration _configuration;
    private readonly string _adminConnectionString;
    private readonly string _testConnectionString;
    private string _databaseName = string.Empty;
    private string _isolatedConnectionString = string.Empty;

    public InventoryServiceIntegrationTests()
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
    public async Task ReceiveIdempotencyOpposingTransfersAndRbacWorkCorrectly()
    {
        var now = DateTime.UtcNow;
        var tenant = Tenant.Create("inv-svc-org", "Inventory Svc Org", TenantStatus.Active);
        var owner = User.Create("inv-owner@example.com", "hash", UserStatus.Active, now);
        var member = User.Create("inv-member@example.com", "hash", UserStatus.Active, now);
        var ownerM = TenantMembership.Create(tenant.Id, owner.Id, TenantMembershipRole.Owner, TenantMembershipStatus.Active);
        var memberM = TenantMembership.Create(tenant.Id, member.Id, TenantMembershipRole.Member, TenantMembershipStatus.Active);

        await using (var seed = CreateDbContext())
        {
            seed.Tenants.Add(tenant);
            seed.Users.AddRange(owner, member);
            using (seed.CreatePrivilegedTenantBypassScope("Seed inventory service test"))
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
        var fac = new FacilityService(dbOwner, evalOwner, siteAccessOwner, TimeProvider.System, NullLogger<FacilityService>.Instance);
        var invOwner = new InventoryService(dbOwner, evalOwner, siteAccessOwner, TimeProvider.System);

        var site1 = (await fac.CreateSiteAsync(new CreateSiteRequest("INV-S1", "Site 1", null, null, null, null, null))).Data!.Id;
        var site2 = (await fac.CreateSiteAsync(new CreateSiteRequest("INV-S2", "Site 2", null, null, null, null, null))).Data!.Id;
        await siteAccessOwner.GrantSiteAssignmentAsync(new GrantSiteAssignmentRequest(memberM.Id, site1));

        var part = (await invOwner.CreatePartAsync(new CreateSparePartRequest("BRG-205", "Ball Bearing", null, "EA", 15m, 2m))).Data!;
        var store1 = (await invOwner.CreateStoreAsync(new CreateInventoryStoreRequest(site1, "ST-1", "Store 1", null))).Data!;
        var store2 = (await invOwner.CreateStoreAsync(new CreateInventoryStoreRequest(site2, "ST-2", "Store 2", null))).Data!;

        // Receive 10 into Store 1 + idempotent duplicate replay
        var rec1 = await invOwner.ReceiveStockAsync(new ReceiveStockRequest(store1.Id, part.Id, 10m, null, "rcv-1", "Initial"));
        var recDup = await invOwner.ReceiveStockAsync(new ReceiveStockRequest(store1.Id, part.Id, 10m, null, "rcv-1", "Duplicate"));
        Assert.True(rec1.IsSuccess);
        Assert.True(recDup.IsSuccess);
        Assert.Equal(rec1.Data!.Id, recDup.Data!.Id);

        // Receive 5 into Store 2
        await invOwner.ReceiveStockAsync(new ReceiveStockRequest(store2.Id, part.Id, 5m, null, "rcv-2", "Initial 2"));

        // Concurrent opposing transfers: Store 1 -> Store 2 (3) and Store 2 -> Store 1 (2)
        await using var dbOwner2 = CreateDbContext(accOwner);
        var evalOwner2 = new StubEvaluator(tenant.Id, owner.Id, ownerM.Id, TenantMembershipRole.Owner);
        var invOwner2 = new InventoryService(dbOwner2, evalOwner2, new SiteAccessEvaluator(dbOwner2, evalOwner2, TimeProvider.System), TimeProvider.System);

        var tResults = await Task.WhenAll(
            invOwner.TransferStockAsync(new TransferStockRequest(store1.Id, store2.Id, part.Id, 3m, "tx-1-2", null)),
            invOwner2.TransferStockAsync(new TransferStockRequest(store2.Id, store1.Id, part.Id, 2m, "tx-2-1", null)));
        Assert.All(tResults, r => Assert.True(r.IsSuccess));

        var balances = await invOwner.ListBalancesAsync(partId: part.Id);
        Assert.True(balances.IsSuccess);
        var b1 = balances.Data!.Items.Single(b => b.StoreId == store1.Id);
        var b2 = balances.Data!.Items.Single(b => b.StoreId == store2.Id);
        Assert.Equal(9m, b1.OnHandQuantity); // 10 - 3 + 2
        Assert.Equal(6m, b2.OnHandQuantity); // 5 + 3 - 2

        // Member sees ONLY Store 1 (Site 1), denied Store 2 & denied Receive/Adjust
        var accMember = new TenantContextAccessor();
        accMember.SetContext(new TenantContext(tenant.Id, tenant.Slug, tenant.DisplayName, member.Id, memberM.Id, TenantMembershipRole.Member, TenantMembershipStatus.Active, now));
        await using var dbMember = CreateDbContext(accMember);
        var evalMember = new StubEvaluator(tenant.Id, member.Id, memberM.Id, TenantMembershipRole.Member);
        var invMember = new InventoryService(dbMember, evalMember, new SiteAccessEvaluator(dbMember, evalMember, TimeProvider.System), TimeProvider.System);

        var memberStores = await invMember.ListStoresAsync();
        Assert.True(memberStores.IsSuccess);
        Assert.Single(memberStores.Data!.Items);
        Assert.Equal(store1.Id, memberStores.Data.Items[0].Id);

        var memberReceive = await invMember.ReceiveStockAsync(new ReceiveStockRequest(store1.Id, part.Id, 1m, null, "mem-rcv", null));
        Assert.False(memberReceive.IsSuccess);
        Assert.Equal(InventoryOperationErrorKind.Forbidden, memberReceive.ErrorKind);
    }
}

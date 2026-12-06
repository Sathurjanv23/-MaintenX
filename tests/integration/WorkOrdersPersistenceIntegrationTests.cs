namespace MaintenX.IntegrationTests;

using MaintenX.Api.Application.Tenancy.Context;
using MaintenX.Api.Domain.Assets;
using MaintenX.Api.Domain.Auth;
using MaintenX.Api.Domain.Facilities;
using MaintenX.Api.Domain.Tenants;
using MaintenX.Api.Domain.WorkOrders;
using MaintenX.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Xunit;

public sealed class WorkOrdersPersistenceIntegrationTests : IAsyncLifetime
{
    private readonly IConfiguration _configuration;
    private readonly string _adminConnectionString;
    private readonly string _testConnectionString;
    private string _databaseName = string.Empty;
    private string _isolatedConnectionString = string.Empty;

    public WorkOrdersPersistenceIntegrationTests()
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

    [Fact]
    public async Task WorkOrderCompositeFks_IdempotencyKey_AndSiteAssignmentUniqueness_EnforcedByPostgres()
    {
        var now = DateTime.UtcNow;
        var tenantA = Tenant.Create("wo-a", "WO Org A", TenantStatus.Active);
        var tenantB = Tenant.Create("wo-b", "WO Org B", TenantStatus.Active);
        var user = User.Create("wo-user@maintenx.test", "hashed-password", UserStatus.Active, now);
        var userId = user.Id;
        var membership = TenantMembership.Create(tenantA.Id, userId, TenantMembershipRole.Member, TenantMembershipStatus.Active);

        using (var seed = CreateDbContext())
        {
            seed.Users.Add(user);
            seed.Tenants.AddRange(tenantA, tenantB);
            using (var bypass = seed.CreatePrivilegedTenantBypassScope("Seed membership"))
            {
                seed.TenantMemberships.Add(membership);
                await seed.SaveChangesAsync();
            }
        }

        var accessorA = new TenantContextAccessor();
        accessorA.SetContext(new TenantContext(tenantA.Id, tenantA.Slug, tenantA.DisplayName, userId, membership.Id, TenantMembershipRole.Owner, TenantMembershipStatus.Active, now));

        var site1 = Site.Create(tenantA.Id, "S1", "Site 1", utcNow: now);
        var site2 = Site.Create(tenantA.Id, "S2", "Site 2", utcNow: now);
        var bld2 = Building.Create(site2, "B2", "Building 2", utcNow: now);

        using (var dbA = CreateDbContext(accessorA))
        {
            dbA.Sites.AddRange(site1, site2);
            dbA.Buildings.Add(bld2);
            dbA.TenantSiteAssignments.Add(TenantSiteAssignment.Grant(tenantA.Id, membership.Id, site1.Id, userId, now));
            await dbA.SaveChangesAsync();
        }

        // Duplicate active site assignment rejected
        using (var dbA = CreateDbContext(accessorA))
        {
            dbA.TenantSiteAssignments.Add(TenantSiteAssignment.Grant(tenantA.Id, membership.Id, site1.Id, userId, now));
            await Assert.ThrowsAsync<DbUpdateException>(() => dbA.SaveChangesAsync());
        }

        // Valid work order + history
        var wo = WorkOrder.Create(
            tenantA.Id, "WO-000001", "Leaking pipe", "Pipe leak in mechanical room",
            WorkOrderCategory.Plumbing, WorkOrderPriority.High, userId,
            site1.Id, null, null, null, null, null, null, "req-1", now);
        var hist = WorkOrderHistory.Record(
            tenantA.Id, wo.Id, userId, WorkOrderAction.Created, null, WorkOrderStatus.Open,
            null, null, "Reported", now, 1, "corr-1");

        using (var dbA = CreateDbContext(accessorA))
        {
            dbA.WorkOrders.Add(wo);
            dbA.WorkOrderHistories.Add(hist);
            await dbA.SaveChangesAsync();
        }

        // Duplicate idempotency key rejected
        using (var dbA = CreateDbContext(accessorA))
        {
            var dupIdem = WorkOrder.Create(
                tenantA.Id, "WO-000002", "Dup", "Dup",
                WorkOrderCategory.Plumbing, WorkOrderPriority.High, userId,
                site1.Id, null, null, null, null, null, null, "req-1", now);
            dbA.WorkOrders.Add(dupIdem);
            await Assert.ThrowsAsync<DbUpdateException>(() => dbA.SaveChangesAsync());
        }

        // Mismatched site1 + bld2 rejected by composite FK
        using (var dbA = CreateDbContext(accessorA))
        {
            var badHier = WorkOrder.Create(
                tenantA.Id, "WO-000003", "Bad", "Bad",
                WorkOrderCategory.General, WorkOrderPriority.Low, userId,
                site1.Id, bld2.Id, null, null, null, null, null, null, now);
            dbA.WorkOrders.Add(badHier);
            await Assert.ThrowsAsync<DbUpdateException>(() => dbA.SaveChangesAsync());
        }
    }
}

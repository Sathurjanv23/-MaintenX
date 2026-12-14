namespace MaintenX.IntegrationTests;

using MaintenX.Api.Domain.Facilities;
using MaintenX.Api.Domain.Inventory;
using MaintenX.Api.Domain.Tenants;
using MaintenX.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Xunit;

public sealed class InventoryPersistenceIntegrationTests : IAsyncLifetime
{
    private readonly IConfiguration _configuration;
    private readonly string _adminConnectionString;
    private readonly string _testConnectionString;
    private string _databaseName = string.Empty;
    private string _isolatedConnectionString = string.Empty;

    public InventoryPersistenceIntegrationTests()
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

    private MaintenXDbContext CreateDbContext() =>
        new(new DbContextOptionsBuilder<MaintenXDbContext>().UseNpgsql(_isolatedConnectionString).Options);

    [Fact]
    public async Task ModelHasNoPendingChangesAndEnforcesConstraintsAndCompositeTenantFks()
    {
        var now = DateTime.UtcNow;
        await using var db = CreateDbContext();
        Assert.False(await db.Database.HasPendingModelChangesAsync());

        var tenantA = Tenant.Create("inv-p-a", "Inventory Persist A", TenantStatus.Active);
        var tenantB = Tenant.Create("inv-p-b", "Inventory Persist B", TenantStatus.Active);
        var siteA = Site.Create(tenantA.Id, "S-A", "Site A", null, null, null, null, null, null, "UTC", null, null, null);

        db.Tenants.AddRange(tenantA, tenantB);
        using (db.CreatePrivilegedTenantBypassScope("Seed inventory persistence test"))
        {
            db.Sites.Add(siteA);
            var partA = SparePart.Create(tenantA.Id, "FLT-100", "Air Filter", null, "EA", 14.50m, 2m, now);
            var storeA = InventoryStore.Create(tenantA.Id, siteA.Id, "MAIN-A", "Main Store A", null, now);
            db.SpareParts.Add(partA);
            db.InventoryStores.Add(storeA);
            await db.SaveChangesAsync();

            // Duplicate SKU in same tenant fails
            db.SpareParts.Add(SparePart.Create(tenantA.Id, "flt-100", "Duplicate SKU", null, "EA", 10m, 1m, now));
            await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
            db.ChangeTracker.Clear();

            // Cross-tenant store -> site FK fails
            db.InventoryStores.Add(InventoryStore.Create(tenantB.Id, siteA.Id, "CROSS-B", "Cross Tenant Store", null, now));
            await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        }
    }
}

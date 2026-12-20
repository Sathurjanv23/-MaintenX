namespace MaintenX.IntegrationTests;

using MaintenX.Api.Domain.Tenants;
using MaintenX.Api.Domain.Vendors;
using MaintenX.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Xunit;

public sealed class VendorPersistenceIntegrationTests : IAsyncLifetime
{
    private readonly IConfiguration _configuration;
    private readonly string _adminConnectionString;
    private readonly string _testConnectionString;
    private string _databaseName = string.Empty;
    private string _isolatedConnectionString = string.Empty;

    public VendorPersistenceIntegrationTests()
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
    public async Task HasNoPendingModelChanges_And_EnforcesCompositeTenantFkOnVendorGrants()
    {
        var now = new DateTime(2026, 12, 20, 11, 0, 0, DateTimeKind.Utc);
        await using var db = CreateDbContext();

        Assert.False(db.Database.HasPendingModelChanges());

        var tenantA = Tenant.Create("vnd-a", "Vendor Org A", TenantStatus.Active);
        var tenantB = Tenant.Create("vnd-b", "Vendor Org B", TenantStatus.Active);
        db.Tenants.AddRange(tenantA, tenantB);

        var vendorA = VendorOrganization.Create(tenantA.Id, "VND-1", "Apex HVAC", "HVAC", "ops@apex.test", now);
        using (db.CreatePrivilegedTenantBypassScope("Seed vendor persistence test"))
        {
            db.VendorOrganizations.Add(vendorA);
            await db.SaveChangesAsync();

            var crossGrant = VendorContactGrant.Create(tenantB.Id, vendorA.Id, Guid.NewGuid(), Guid.NewGuid(), null, now);
            db.VendorContactGrants.Add(crossGrant);
            await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        }
    }
}

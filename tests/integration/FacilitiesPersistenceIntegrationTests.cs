namespace MaintenX.IntegrationTests;

using MaintenX.Api.Application.Tenancy.Context;
using MaintenX.Api.Domain.Facilities;
using MaintenX.Api.Domain.Tenants;
using MaintenX.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Xunit;

public sealed class FacilitiesPersistenceIntegrationTests : IAsyncLifetime
{
    private readonly IConfiguration _configuration;
    private readonly string _adminConnectionString;
    private readonly string _testConnectionString;
    private string _databaseName = string.Empty;
    private string _isolatedConnectionString = string.Empty;

    public FacilitiesPersistenceIntegrationTests()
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

    [Fact]
    public async Task CompositeForeignKeys_RejectCrossTenantParent_AndEnforceUniqueCodes()
    {
        var now = DateTime.UtcNow;
        var tenantA = Tenant.Create("fac-a", "Facility Org A", TenantStatus.Active);
        var tenantB = Tenant.Create("fac-b", "Facility Org B", TenantStatus.Active);

        using (var seedDb = CreateDbContext())
        {
            seedDb.Tenants.AddRange(tenantA, tenantB);
            await seedDb.SaveChangesAsync();
        }

        var accessorA = new TenantContextAccessor();
        accessorA.SetContext(new TenantContext(tenantA.Id, tenantA.Slug, tenantA.DisplayName, Guid.NewGuid(), Guid.NewGuid(), TenantMembershipRole.Owner, TenantMembershipStatus.Active, now));

        var siteA = Site.Create(tenantA.Id, "HQ", "Headquarters", utcNow: now);
        var buildingA = Building.Create(siteA, "BLD-1", "Tower 1", utcNow: now);
        var floorA = Floor.Create(buildingA, -1, "B1", "Basement 1", utcNow: now);
        var unitA = FacilityUnit.Create(floorA, "RM-1", "Pump Room", utcNow: now);

        using (var dbA = CreateDbContext(accessorA))
        {
            dbA.Sites.Add(siteA);
            dbA.Buildings.Add(buildingA);
            dbA.Floors.Add(floorA);
            dbA.FacilityUnits.Add(unitA);
            await dbA.SaveChangesAsync();

            // Duplicate normalized code within same tenant must fail unique constraint
            dbA.Sites.Add(Site.Create(tenantA.Id, "hq", "Duplicate HQ", utcNow: now));
            await Assert.ThrowsAsync<DbUpdateException>(() => dbA.SaveChangesAsync());
            dbA.ChangeTracker.Clear();
        }

        // Cross-tenant global query filter isolation
        var accessorB = new TenantContextAccessor();
        accessorB.SetContext(new TenantContext(tenantB.Id, tenantB.Slug, tenantB.DisplayName, Guid.NewGuid(), Guid.NewGuid(), TenantMembershipRole.Owner, TenantMembershipStatus.Active, now));

        using (var dbB = CreateDbContext(accessorB))
        {
            Assert.Empty(await dbB.Sites.ToListAsync());
            Assert.Empty(await dbB.Buildings.ToListAsync());
            Assert.Empty(await dbB.Floors.ToListAsync());
            Assert.Empty(await dbB.FacilityUnits.ToListAsync());

            // Attempting to insert a building in Tenant B pointing to Site A must fail composite FK
            await Assert.ThrowsAnyAsync<Exception>(() =>
                dbB.Database.ExecuteSqlInterpolatedAsync(
                    $"INSERT INTO platform.buildings (id, tenant_id, site_id, code, name, status, created_at_utc, updated_at_utc, version) VALUES ({Guid.NewGuid()}, {tenantB.Id}, {siteA.Id}, 'X-BLD', 'Cross Tenant', 'Active', {now}, {now}, 1)"));
        }
    }
}

namespace MaintenX.IntegrationTests;

using MaintenX.Api.Application.Tenancy.Context;
using MaintenX.Api.Domain.Assets;
using MaintenX.Api.Domain.Facilities;
using MaintenX.Api.Domain.Tenants;
using MaintenX.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Xunit;

public sealed class AssetsPersistenceIntegrationTests : IAsyncLifetime
{
    private readonly IConfiguration _configuration;
    private readonly string _adminConnectionString;
    private readonly string _testConnectionString;
    private string _databaseName = string.Empty;
    private string _isolatedConnectionString = string.Empty;

    public AssetsPersistenceIntegrationTests()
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
    public async Task CompositeForeignKeys_EnforceTenantAndFacilityHierarchy_AndUniqueAssetTags()
    {
        var now = DateTime.UtcNow;
        var tenantA = Tenant.Create("asset-a", "Asset Org A", TenantStatus.Active);
        var tenantB = Tenant.Create("asset-b", "Asset Org B", TenantStatus.Active);

        using (var seedDb = CreateDbContext())
        {
            seedDb.Tenants.AddRange(tenantA, tenantB);
            await seedDb.SaveChangesAsync();
        }

        var accessorA = new TenantContextAccessor();
        accessorA.SetContext(new TenantContext(tenantA.Id, tenantA.Slug, tenantA.DisplayName, Guid.NewGuid(), Guid.NewGuid(), TenantMembershipRole.Owner, TenantMembershipStatus.Active, now));

        var siteA1 = Site.Create(tenantA.Id, "S1", "Site 1", utcNow: now);
        var siteA2 = Site.Create(tenantA.Id, "S2", "Site 2", utcNow: now);
        var bldA1 = Building.Create(siteA1, "B1", "Building 1", utcNow: now);
        var bldA2 = Building.Create(siteA2, "B2", "Building 2", utcNow: now);
        var flrA1 = Floor.Create(bldA1, 1, "F1", "Floor 1", utcNow: now);
        var unitA1 = FacilityUnit.Create(flrA1, "U1", "Unit 1", utcNow: now);
        var catA = AssetCategory.Create(tenantA.Id, "HVAC", "HVAC", null, now);

        using (var dbA = CreateDbContext(accessorA))
        {
            dbA.Sites.AddRange(siteA1, siteA2);
            dbA.Buildings.AddRange(bldA1, bldA2);
            dbA.Floors.Add(flrA1);
            dbA.FacilityUnits.Add(unitA1);
            dbA.AssetCategories.Add(catA);
            await dbA.SaveChangesAsync();
        }

        // Valid site-level and full-hierarchy assets
        var siteAsset = Asset.Create(
            tenantA.Id, catA.Id, "AST-001", "Site Generator", null, "Caterpillar", "CAT-500", "SN-1",
            siteA1.Id, null, null, null, null, null, null, null, null, null, AssetStatus.Operational, now);
        var unitAsset = Asset.Create(
            tenantA.Id, catA.Id, "AST-002", "Room Chiller", null, "Trane", "T-100", "SN-2",
            siteA1.Id, bldA1.Id, flrA1.Id, unitA1.Id, null, null, null, null, null, null, AssetStatus.Operational, now);
        var history = AssetLifecycleHistory.Record(
            tenantA.Id, unitAsset.Id, Guid.NewGuid(), AssetLifecycleAction.Created,
            null, AssetStatus.Operational, null, null, null, null,
            siteA1.Id, bldA1.Id, flrA1.Id, unitA1.Id, "Initial registration", now, 1, "corr-1");

        using (var dbA = CreateDbContext(accessorA))
        {
            dbA.Assets.AddRange(siteAsset, unitAsset);
            dbA.AssetLifecycleHistories.Add(history);
            await dbA.SaveChangesAsync();
        }

        // Duplicate normalized asset tag in same tenant rejected by unique index
        using (var dbA = CreateDbContext(accessorA))
        {
            var dup = Asset.Create(
                tenantA.Id, catA.Id, "ast-001", "Duplicate Tag", null, null, null, null,
                siteA1.Id, null, null, null, null, null, null, null, null, null, AssetStatus.Operational, now);
            dbA.Assets.Add(dup);
            await Assert.ThrowsAsync<DbUpdateException>(() => dbA.SaveChangesAsync());
        }

        // Mismatched siteA1 + bldA2 (belongs to siteA2) rejected by composite FK
        using (var dbA = CreateDbContext(accessorA))
        {
            var badHierarchy = Asset.Create(
                tenantA.Id, catA.Id, "AST-BAD", "Bad Hierarchy", null, null, null, null,
                siteA1.Id, bldA2.Id, null, null, null, null, null, null, null, null, AssetStatus.Operational, now);
            dbA.Assets.Add(badHierarchy);
            await Assert.ThrowsAsync<DbUpdateException>(() => dbA.SaveChangesAsync());
        }

        // Tenant B cannot see Tenant A's assets
        var accessorB = new TenantContextAccessor();
        accessorB.SetContext(new TenantContext(tenantB.Id, tenantB.Slug, tenantB.DisplayName, Guid.NewGuid(), Guid.NewGuid(), TenantMembershipRole.Owner, TenantMembershipStatus.Active, now));
        using (var dbB = CreateDbContext(accessorB))
        {
            Assert.Empty(await dbB.Assets.ToListAsync());
            Assert.Empty(await dbB.AssetCategories.ToListAsync());
        }
    }
}

namespace MaintenX.IntegrationTests;

using MaintenX.Api.Domain.Budgets;
using MaintenX.Api.Domain.Facilities;
using MaintenX.Api.Domain.Tenants;
using MaintenX.Api.Domain.WorkOrders;
using MaintenX.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Xunit;

public sealed class BudgetPersistenceIntegrationTests : IAsyncLifetime
{
    private readonly IConfiguration _configuration;
    private readonly string _adminConnectionString;
    private readonly string _testConnectionString;
    private string _databaseName = string.Empty;
    private string _isolatedConnectionString = string.Empty;

    public BudgetPersistenceIntegrationTests()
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
    public async Task HasNoPendingModelChanges_And_PersistsBudgetsWithRevisionsAndCompositeKeys()
    {
        var now = new DateTime(2026, 12, 14, 14, 0, 0, DateTimeKind.Utc);
        await using var db = CreateDbContext();

        Assert.False(db.Database.HasPendingModelChanges());

        var tenantA = Tenant.Create("budget-a", "Budget Org A", TenantStatus.Active);
        var tenantB = Tenant.Create("budget-b", "Budget Org B", TenantStatus.Active);
        var siteA = Site.Create(tenantA.Id, "SITE-A", "Site A");
        var ownerId = Guid.NewGuid();

        db.Tenants.AddRange(tenantA, tenantB);
        using (db.CreatePrivilegedTenantBypassScope("Seed budget persistence test"))
        {
            db.Sites.Add(siteA);

            var budget = MaintenanceBudget.Create(
                tenantA.Id,
                "FY26-Q4",
                "Q4 Site A HVAC",
                siteA.Id,
                WorkOrderCategory.Hvac,
                "CC-100",
                BudgetPeriodType.Quarterly,
                new DateTime(2026, 10, 1, 0, 0, 0, DateTimeKind.Utc),
                new DateTime(2027, 1, 1, 0, 0, 0, DateTimeKind.Utc),
                "USD",
                15000m,
                ownerId,
                "Initial",
                now);
            var rev = budget.Activate(ownerId, "Approved", now.AddMinutes(1));

            db.MaintenanceBudgets.Add(budget);
            db.MaintenanceBudgetRevisions.Add(rev);
            await db.SaveChangesAsync();

            // Cross-tenant SiteId reference must fail composite FK
            var crossTenantBudget = MaintenanceBudget.Create(
                tenantB.Id,
                "FY26-CROSS",
                "Cross tenant",
                siteA.Id,
                null,
                null,
                BudgetPeriodType.Monthly,
                now,
                now.AddDays(30),
                "USD",
                5000m,
                ownerId,
                null,
                now);
            db.MaintenanceBudgets.Add(crossTenantBudget);
            await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        }
    }
}

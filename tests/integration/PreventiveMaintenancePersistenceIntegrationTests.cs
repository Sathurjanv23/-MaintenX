namespace MaintenX.IntegrationTests;

using MaintenX.Api.Application.Tenancy.Context;
using MaintenX.Api.Domain.Assets;
using MaintenX.Api.Domain.Auth;
using MaintenX.Api.Domain.Facilities;
using MaintenX.Api.Domain.MaintenanceSchedules;
using MaintenX.Api.Domain.Tenants;
using MaintenX.Api.Domain.WorkOrders;
using MaintenX.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Xunit;

public sealed class PreventiveMaintenancePersistenceIntegrationTests : IAsyncLifetime
{
    private readonly IConfiguration _configuration;
    private readonly string _adminConnectionString;
    private readonly string _testConnectionString;
    private string _databaseName = string.Empty;
    private string _isolatedConnectionString = string.Empty;

    public PreventiveMaintenancePersistenceIntegrationTests()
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

    [Fact]
    public async Task Migration_TenantIsolation_AndOccurrenceUniqueness_EnforcedInPostgreSql()
    {
        var now = DateTime.UtcNow;
        var tenantA = Tenant.Create("pm-pers-a", "PM Persist A", TenantStatus.Active);
        var tenantB = Tenant.Create("pm-pers-b", "PM Persist B", TenantStatus.Active);
        var userA = User.Create("pm-a@example.com", "hash", UserStatus.Active, now);
        var siteA = Site.Create(tenantA.Id, "S1", "Site A", null, null, null, null, null, null, "UTC", null, null, null, now);
        var catA = AssetCategory.Create(tenantA.Id, "HVAC", "HVAC", null, now);
        var assetA = Asset.Create(tenantA.Id, catA.Id, "AHU-1", "AHU 1", null, null, null, null, siteA.Id, null, null, null, null, null, null, null, null, null, AssetStatus.Operational, now);

        using (var seed = CreateDbContext())
        {
            seed.Tenants.AddRange(tenantA, tenantB);
            seed.Users.Add(userA);
            using (seed.CreatePrivilegedTenantBypassScope("Seed PM persistence test"))
            {
                seed.Sites.Add(siteA);
                seed.AssetCategories.Add(catA);
                seed.Assets.Add(assetA);
                await seed.SaveChangesAsync();
            }
        }

        var accessorA = new TenantContextAccessor();
        accessorA.SetContext(new TenantContext(tenantA.Id, tenantA.Slug, tenantA.DisplayName, userA.Id, Guid.NewGuid(), TenantMembershipRole.Owner, TenantMembershipStatus.Active, now));

        using var dbA = CreateDbContext(accessorA);
        var checklist = MaintenanceChecklist.Create(tenantA.Id, "Filter PM", null, "PPE required", [("Inspect belt", null, true)], now);
        var team = TechnicianTeam.Create(tenantA.Id, "HVAC Crew", null, siteA.Id, now);
        var rule = CalendarRecurrenceRule.Create(CalendarRecurrenceFrequency.Monthly, dayOfMonth: 15);
        var schedule = MaintenanceSchedule.CreateCalendar(
            tenantA.Id, "PM-001", "Monthly Filter", "Replace filter", "LOTO",
            WorkOrderCategory.Hvac, WorkOrderPriority.Medium, 60, 2,
            siteA.Id, null, null, null, assetA.Id, checklist.Id, team.Id, null,
            rule, now, null, userA.Id, now, activateImmediately: true, initialNextDueAtUtc: now.AddDays(10));

        var occ1 = MaintenanceScheduleOccurrence.CreatePending(tenantA.Id, schedule.Id, "CAL:2026-12-15", 1, now.AddDays(10), null, now);

        dbA.MaintenanceChecklists.Add(checklist);
        dbA.TechnicianTeams.Add(team);
        dbA.MaintenanceSchedules.Add(schedule);
        dbA.MaintenanceScheduleOccurrences.Add(occ1);
        await dbA.SaveChangesAsync();

        // Duplicate OccurrenceKey for same (TenantId, ScheduleId) must fail unique index
        var dupOcc = MaintenanceScheduleOccurrence.CreatePending(tenantA.Id, schedule.Id, "CAL:2026-12-15", 2, now.AddDays(10), null, now);
        dbA.MaintenanceScheduleOccurrences.Add(dupOcc);
        await Assert.ThrowsAsync<DbUpdateException>(() => dbA.SaveChangesAsync());
        dbA.ChangeTracker.Clear();

        // Cross-tenant isolation: Tenant B sees 0 schedules/checklists/teams
        var accessorB = new TenantContextAccessor();
        accessorB.SetContext(new TenantContext(tenantB.Id, tenantB.Slug, tenantB.DisplayName, userA.Id, Guid.NewGuid(), TenantMembershipRole.Owner, TenantMembershipStatus.Active, now));
        using var dbB = CreateDbContext(accessorB);

        Assert.Equal(0, await dbB.MaintenanceSchedules.CountAsync());
        Assert.Equal(0, await dbB.MaintenanceChecklists.CountAsync());
        Assert.Equal(0, await dbB.TechnicianTeams.CountAsync());
    }
}

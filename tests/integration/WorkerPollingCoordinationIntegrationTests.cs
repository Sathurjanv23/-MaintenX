namespace MaintenX.IntegrationTests;

using MaintenX.Api.Application.Authorization.Contracts;
using MaintenX.Api.Application.Authorization.Services;
using MaintenX.Api.Application.Facilities.Contracts;
using MaintenX.Api.Application.Facilities.Services;
using MaintenX.Api.Application.MaintenanceSchedules;
using MaintenX.Api.Application.MaintenanceSchedules.Contracts;
using MaintenX.Api.Application.MaintenanceSchedules.Services;
using MaintenX.Api.Application.Tenancy;
using MaintenX.Api.Application.Tenancy.Context;
using MaintenX.Api.Application.WorkOrders;
using MaintenX.Api.Application.WorkOrders.Services;
using MaintenX.Api.Domain.Auth;
using MaintenX.Api.Domain.Authorization;
using MaintenX.Api.Domain.MaintenanceSchedules;
using MaintenX.Api.Domain.Tenants;
using MaintenX.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

public sealed class WorkerPollingCoordinationIntegrationTests : IAsyncLifetime
{
    private readonly IConfiguration _configuration;
    private readonly string _adminConnectionString;
    private readonly string _testConnectionString;
    private string _databaseName = string.Empty;
    private string _isolatedConnectionString = string.Empty;

    public WorkerPollingCoordinationIntegrationTests()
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
    public async Task MultiTenantPolling_AndConcurrentWorkerInstances_IsolateTenantsAndPreventDuplicates()
    {
        var now = DateTime.UtcNow;
        var exactStart = new DateTime(now.Year, now.Month, now.Day, now.Hour, now.Minute, 0, DateTimeKind.Utc).AddMinutes(-5);

        var tenantA = Tenant.Create("wrk-a", "Worker Tenant A", TenantStatus.Active);
        var tenantB = Tenant.Create("wrk-b", "Worker Tenant B", TenantStatus.Active);
        var userA = User.Create("wrk-a@example.com", "hash", UserStatus.Active, now);
        var userB = User.Create("wrk-b@example.com", "hash", UserStatus.Active, now);
        var memA = TenantMembership.Create(tenantA.Id, userA.Id, TenantMembershipRole.Owner, TenantMembershipStatus.Active);
        var memB = TenantMembership.Create(tenantB.Id, userB.Id, TenantMembershipRole.Owner, TenantMembershipStatus.Active);

        using (var seed = CreateDbContext())
        {
            seed.Tenants.AddRange(tenantA, tenantB);
            seed.Users.AddRange(userA, userB);
            using (seed.CreatePrivilegedTenantBypassScope("Seed worker polling test"))
            {
                seed.TenantMemberships.AddRange(memA, memB);
                await seed.SaveChangesAsync();
            }
        }

        // Seed 1 due schedule in Tenant A and 1 due schedule in Tenant B
        await SeedDueScheduleAsync(tenantA, userA.Id, memA.Id, exactStart, "PM-WA");
        await SeedDueScheduleAsync(tenantB, userB.Id, memB.Id, exactStart, "PM-WB");

        // Build two independent worker service providers simulating two concurrent worker replicas
        await using var sp1 = BuildWorkerProvider();
        await using var sp2 = BuildWorkerProvider();

        var d1 = sp1.GetRequiredService<IPreventiveMaintenancePollingDispatcher>();
        var d2 = sp2.GetRequiredService<IPreventiveMaintenancePollingDispatcher>();

        var results = await Task.WhenAll(d1.PollAndDispatchOnceAsync(), d2.PollAndDispatchOnceAsync());
        var allErrors = string.Join(" | ", results.Where(r => r.Errors is not null).SelectMany(r => r.Errors!));
        Assert.True(results.Sum(r => r.FailedSchedules) == 0, $"Worker errors: {allErrors}");
        Assert.True(results.Sum(r => r.DiscoveredSchedules) >= 2);
        Assert.Equal(2, results.Sum(r => r.GeneratedWorkOrders));

        using var verifyDb = CreateDbContext();
        using (verifyDb.CreatePrivilegedTenantBypassScope("Verify multi-tenant worker generation"))
        {
            var wosA = await verifyDb.WorkOrders.Where(w => w.TenantId == tenantA.Id).ToListAsync();
            var wosB = await verifyDb.WorkOrders.Where(w => w.TenantId == tenantB.Id).ToListAsync();
            Assert.Single(wosA);
            Assert.Single(wosB);
        }
    }

    private async Task SeedDueScheduleAsync(Tenant tenant, Guid userId, Guid membershipId, DateTime exactStart, string code)
    {
        var acc = new TenantContextAccessor();
        acc.SetContext(new TenantContext(tenant.Id, tenant.Slug, tenant.DisplayName, userId, membershipId, TenantMembershipRole.Owner, TenantMembershipStatus.Active, DateTime.UtcNow));
        using var db = CreateDbContext(acc);
        var eval = new StubEvaluator(tenant.Id, userId, membershipId, TenantMembershipRole.Owner);
        var siteAccess = new SiteAccessEvaluator(db, eval, TimeProvider.System);
        var facSvc = new FacilityService(db, eval, siteAccess, TimeProvider.System, NullLogger<FacilityService>.Instance);
        var schedSvc = new MaintenanceScheduleService(db, eval, siteAccess, new CalendarRecurrenceEngine(), TimeProvider.System, NullLogger<MaintenanceScheduleService>.Instance);

        var site = (await facSvc.CreateSiteAsync(new CreateSiteRequest("S1", "Site 1"))).Data!;
        var res = await schedSvc.CreateScheduleAsync(new CreateMaintenanceScheduleRequest(
            code, $"Schedule {code}", "Routine inspection", MaintenanceRecurrenceType.Calendar,
            site.Id, exactStart,
            CalendarRule: new CalendarRecurrenceRuleRequest(CalendarRecurrenceFrequency.Daily, TimeOfDayMinutes: exactStart.Hour * 60 + exactStart.Minute)));
        Assert.True(res.IsSuccess, res.ErrorMessage);
    }

    private sealed class ThrowingPermissionEvaluator : ITenantPermissionEvaluator
    {
        public Task<PermissionEvaluationResult> EvaluateAsync(
            PermissionKey? permission,
            Guid? expectedTenantId = null,
            CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("Worker must not invoke user ITenantPermissionEvaluator.");
    }

    private ServiceProvider BuildWorkerProvider()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(TimeProvider.System);
        services.AddMaintenXTenancy();
        services.AddDbContext<MaintenXDbContext>(opt => opt.UseNpgsql(_isolatedConnectionString));
        services.AddScoped<ITenantPermissionEvaluator, ThrowingPermissionEvaluator>();
        services.AddWorkOrdersModule();
        services.AddMaintenanceSchedulesCore();
        return services.BuildServiceProvider();
    }
}

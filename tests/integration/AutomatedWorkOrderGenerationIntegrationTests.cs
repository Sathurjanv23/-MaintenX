namespace MaintenX.IntegrationTests;

using MaintenX.Api.Application.Assets.Contracts;
using MaintenX.Api.Application.Assets.Services;
using MaintenX.Api.Application.Authorization.Contracts;
using MaintenX.Api.Application.Authorization.Services;
using MaintenX.Api.Application.Facilities.Contracts;
using MaintenX.Api.Application.Facilities.Services;
using MaintenX.Api.Application.MaintenanceSchedules.Contracts;
using MaintenX.Api.Application.MaintenanceSchedules.Services;
using MaintenX.Api.Application.Tenancy.Context;
using MaintenX.Api.Application.WorkOrders.Contracts;
using MaintenX.Api.Application.WorkOrders.Services;
using MaintenX.Api.Domain.Auth;
using MaintenX.Api.Domain.Authorization;
using MaintenX.Api.Domain.MaintenanceSchedules;
using MaintenX.Api.Domain.Tenants;
using MaintenX.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

public sealed class AutomatedWorkOrderGenerationIntegrationTests : IAsyncLifetime
{
    private readonly IConfiguration _configuration;
    private readonly string _adminConnectionString;
    private readonly string _testConnectionString;
    private string _databaseName = string.Empty;
    private string _isolatedConnectionString = string.Empty;

    public AutomatedWorkOrderGenerationIntegrationTests()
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
    public async Task AutomatedGeneration_CalendarAndRuntime_IdempotentWithChecklistSnapshotAndSystemActor()
    {
        var now = new DateTime(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc);
        var tenant = Tenant.Create("pm-gen-org", "PM Gen Org", TenantStatus.Active);
        var owner = User.Create("pmgen-owner@example.com", "hash", UserStatus.Active, now);
        var tech = User.Create("pmgen-tech@example.com", "hash", UserStatus.Active, now);
        var ownerM = TenantMembership.Create(tenant.Id, owner.Id, TenantMembershipRole.Owner, TenantMembershipStatus.Active);
        var techM = TenantMembership.Create(tenant.Id, tech.Id, TenantMembershipRole.Member, TenantMembershipStatus.Active);

        using (var seed = CreateDbContext())
        {
            seed.Tenants.Add(tenant);
            seed.Users.AddRange(owner, tech);
            using (seed.CreatePrivilegedTenantBypassScope("Seed PM generation test"))
            {
                seed.TenantMemberships.AddRange(ownerM, techM);
                await seed.SaveChangesAsync();
            }
        }

        var accessor = new TenantContextAccessor();
        accessor.SetContext(new TenantContext(tenant.Id, tenant.Slug, tenant.DisplayName, owner.Id, ownerM.Id, TenantMembershipRole.Owner, TenantMembershipStatus.Active, now));
        using var db = CreateDbContext(accessor);

        var eval = new StubEvaluator(tenant.Id, owner.Id, ownerM.Id, TenantMembershipRole.Owner);
        var siteAccess = new SiteAccessEvaluator(db, eval, TimeProvider.System);
        var facSvc = new FacilityService(db, eval, siteAccess, TimeProvider.System, NullLogger<FacilityService>.Instance);
        var astSvc = new AssetService(db, eval, siteAccess, TimeProvider.System, NullLogger<AssetService>.Instance);
        var woSvc = new WorkOrderService(db, eval, siteAccess, TimeProvider.System, NullLogger<WorkOrderService>.Instance);
        var chkSvc = new MaintenanceChecklistService(db, eval, TimeProvider.System);
        var teamSvc = new TechnicianTeamService(db, eval, siteAccess, TimeProvider.System);
        var engine = new CalendarRecurrenceEngine();
        var schedSvc = new MaintenanceScheduleService(db, eval, siteAccess, engine, TimeProvider.System, NullLogger<MaintenanceScheduleService>.Instance);
        var generator = new MaintenanceWorkOrderGenerator(db, woSvc, engine, teamSvc, eval, siteAccess, TimeProvider.System, NullLogger<MaintenanceWorkOrderGenerator>.Instance);

        var site = (await facSvc.CreateSiteAsync(new CreateSiteRequest("S1", "Site 1"))).Data!;
        Assert.True((await siteAccess.GrantSiteAssignmentAsync(new GrantSiteAssignmentRequest(techM.Id, site.Id))).IsSuccess);
        var cat = (await astSvc.CreateCategoryAsync(new CreateAssetCategoryRequest("COMP", "Compressors"))).Data!;
        var asset = (await astSvc.CreateAssetAsync(new CreateAssetRequest(cat.Id, "CMP-01", "Air Compressor", site.Id))).Data!;

        var checklist = (await chkSvc.CreateChecklistAsync(new CreateMaintenanceChecklistRequest(
            "Compressor PM", "Standard checks", "Depressurize tank first",
            [new MaintenanceChecklistItemRequest("Drain condensate", "Open bottom valve", true)]))).Data!;

        var team = (await teamSvc.CreateTeamAsync(new CreateTechnicianTeamRequest("Mechanical", null, site.Id))).Data!;
        Assert.True((await teamSvc.AddMemberAsync(team.Id, new AddTechnicianTeamMemberRequest(techM.Id, true))).IsSuccess);

        // Calendar schedule starting 5 minutes ago on an exact minute boundary so 1 occurrence is due immediately
        var utcNow = DateTime.UtcNow;
        var pastStart = new DateTime(utcNow.Year, utcNow.Month, utcNow.Day, utcNow.Hour, utcNow.Minute, 0, DateTimeKind.Utc).AddMinutes(-5);
        var sched = (await schedSvc.CreateScheduleAsync(new CreateMaintenanceScheduleRequest(
            "PM-COMP-D", "Daily Compressor Check", "Check pressure and oil", MaintenanceRecurrenceType.Calendar,
            site.Id, pastStart, AssetId: asset.Id, ChecklistId: checklist.Id, DefaultTechnicianTeamId: team.Id,
            CalendarRule: new CalendarRecurrenceRuleRequest(CalendarRecurrenceFrequency.Daily, TimeOfDayMinutes: pastStart.Hour * 60 + pastStart.Minute)))).Data!;

        var gen1 = await generator.ProcessScheduleAsync(tenant.Id, sched.Id);
        Assert.Equal(0, gen1.FailedCount);
        Assert.Equal(1, gen1.GeneratedCount);
        var woId = gen1.GeneratedWorkOrderIds[0];

        // Re-running generator is strictly idempotent (0 duplicates)
        var gen2 = await generator.ProcessScheduleAsync(tenant.Id, sched.Id);
        Assert.Equal(0, gen2.GeneratedCount);

        var wo = (await woSvc.GetWorkOrderAsync(woId)).Data!;
        Assert.Equal(MaintenanceSystemActors.PreventiveMaintenanceWorkerId, wo.RequesterUserId);
        Assert.Equal(tech.Id, wo.AssignedToUserId);
        Assert.Equal(team.Id, wo.AssignedTeamId);
        Assert.Equal(sched.Id, wo.MaintenanceScheduleId);
        Assert.Contains("Drain condensate", wo.ChecklistSnapshotJson);
        Assert.Contains("Depressurize tank first", wo.SafetyGuidelines);
    }
}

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
using MaintenX.Api.Domain.WorkOrders;
using MaintenX.Api.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

public sealed class PreventiveMaintenanceSecurityAndConcurrencyTests : IAsyncLifetime
{
    private readonly IConfiguration _configuration;
    private readonly string _adminConnectionString;
    private readonly string _testConnectionString;
    private string _databaseName = string.Empty;
    private string _isolatedConnectionString = string.Empty;

    public PreventiveMaintenanceSecurityAndConcurrencyTests()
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
    public async Task CrossTenantAndSiteAuthorization_EnforcesIsolationAndImmediateRevocation()
    {
        var now = new DateTime(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc);
        var tenantA = Tenant.Create("pm-sec-a", "PM Sec A", TenantStatus.Active);
        var tenantB = Tenant.Create("pm-sec-b", "PM Sec B", TenantStatus.Active);
        var ownerA = User.Create("pmseca-owner@example.com", "hash", UserStatus.Active, now);
        var techA = User.Create("pmseca-tech@example.com", "hash", UserStatus.Active, now);
        var ownerB = User.Create("pmsecb-owner@example.com", "hash", UserStatus.Active, now);

        var ownerAM = TenantMembership.Create(tenantA.Id, ownerA.Id, TenantMembershipRole.Owner, TenantMembershipStatus.Active);
        var techAM = TenantMembership.Create(tenantA.Id, techA.Id, TenantMembershipRole.Member, TenantMembershipStatus.Active);
        var ownerBM = TenantMembership.Create(tenantB.Id, ownerB.Id, TenantMembershipRole.Owner, TenantMembershipStatus.Active);

        using (var seed = CreateDbContext())
        {
            seed.Tenants.AddRange(tenantA, tenantB);
            seed.Users.AddRange(ownerA, techA, ownerB);
            using (seed.CreatePrivilegedTenantBypassScope("Seed PM security test"))
            {
                seed.TenantMemberships.AddRange(ownerAM, techAM, ownerBM);
                await seed.SaveChangesAsync();
            }
        }

        // Tenant A owner creates Site 1, Site 2, Asset 1, Checklist, Team, and Schedule
        var accA = new TenantContextAccessor();
        accA.SetContext(new TenantContext(tenantA.Id, tenantA.Slug, tenantA.DisplayName, ownerA.Id, ownerAM.Id, TenantMembershipRole.Owner, TenantMembershipStatus.Active, now));
        await using var dbA = CreateDbContext(accA);
        var evalA = new StubEvaluator(tenantA.Id, ownerA.Id, ownerAM.Id, TenantMembershipRole.Owner);
        var siteAccessA = new SiteAccessEvaluator(dbA, evalA, TimeProvider.System);
        var facA = new FacilityService(dbA, evalA, siteAccessA, TimeProvider.System, NullLogger<FacilityService>.Instance);
        var astA = new AssetService(dbA, evalA, siteAccessA, TimeProvider.System, NullLogger<AssetService>.Instance);
        var chkA = new MaintenanceChecklistService(dbA, evalA, TimeProvider.System);
        var teamA = new TechnicianTeamService(dbA, evalA, siteAccessA, TimeProvider.System);
        var engine = new CalendarRecurrenceEngine();
        var schedA = new MaintenanceScheduleService(dbA, evalA, siteAccessA, engine, TimeProvider.System, NullLogger<MaintenanceScheduleService>.Instance);

        var site1 = (await facA.CreateSiteAsync(new CreateSiteRequest("S1", "Site One"))).Data!;
        var site2 = (await facA.CreateSiteAsync(new CreateSiteRequest("S2", "Site Two"))).Data!;
        var cat1 = (await astA.CreateCategoryAsync(new CreateAssetCategoryRequest("PUMP", "Pumps"))).Data!;
        var asset1 = (await astA.CreateAssetAsync(new CreateAssetRequest(cat1.Id, "PMP-1", "Main Pump", site1.Id))).Data!;
        var asset2 = (await astA.CreateAssetAsync(new CreateAssetRequest(cat1.Id, "PMP-2", "Site2 Pump", site2.Id))).Data!;

        var checklist = (await chkA.CreateChecklistAsync(new CreateMaintenanceChecklistRequest("Pump Check", null, null, []))).Data!;
        var team = (await teamA.CreateTeamAsync(new CreateTechnicianTeamRequest("Pump Team", null, site1.Id))).Data!;

        var sched1 = (await schedA.CreateScheduleAsync(new CreateMaintenanceScheduleRequest(
            "PM-S1", "Site 1 Schedule", "Inspect pump", MaintenanceRecurrenceType.Calendar,
            site1.Id, now, AssetId: asset1.Id, ChecklistId: checklist.Id, DefaultTechnicianTeamId: team.Id,
            CalendarRule: new CalendarRecurrenceRuleRequest(CalendarRecurrenceFrequency.Daily)))).Data!;
        var sched2 = (await schedA.CreateScheduleAsync(new CreateMaintenanceScheduleRequest(
            "PM-S2", "Site 2 Schedule", "Inspect pump 2", MaintenanceRecurrenceType.Calendar,
            site2.Id, now, AssetId: asset2.Id,
            CalendarRule: new CalendarRecurrenceRuleRequest(CalendarRecurrenceFrequency.Daily)))).Data!;

        // Grant Member access only to Site 1
        var grant = await siteAccessA.GrantSiteAssignmentAsync(new GrantSiteAssignmentRequest(techAM.Id, site1.Id));
        Assert.True(grant.IsSuccess);

        // Tenant B owner cannot see Tenant A entities
        var accB = new TenantContextAccessor();
        accB.SetContext(new TenantContext(tenantB.Id, tenantB.Slug, tenantB.DisplayName, ownerB.Id, ownerBM.Id, TenantMembershipRole.Owner, TenantMembershipStatus.Active, now));
        await using var dbB = CreateDbContext(accB);
        var evalB = new StubEvaluator(tenantB.Id, ownerB.Id, ownerBM.Id, TenantMembershipRole.Owner);
        var siteAccessB = new SiteAccessEvaluator(dbB, evalB, TimeProvider.System);
        var chkB = new MaintenanceChecklistService(dbB, evalB, TimeProvider.System);
        var schedB = new MaintenanceScheduleService(dbB, evalB, siteAccessB, engine, TimeProvider.System, NullLogger<MaintenanceScheduleService>.Instance);
        var meterB = new MeterReadingService(dbB, evalB, siteAccessB, TimeProvider.System, NullLogger<MeterReadingService>.Instance);

        Assert.Equal(MaintenanceOperationErrorKind.NotFound, (await schedB.GetScheduleAsync(sched1.Id)).ErrorKind);
        Assert.Equal(MaintenanceOperationErrorKind.NotFound, (await chkB.GetChecklistAsync(checklist.Id)).ErrorKind);
        Assert.Equal(MeterOperationErrorKind.NotFound, (await meterB.ListMeterReadingsAsync(asset1.Id)).ErrorKind);

        // Member in Tenant A can access Site 1 schedule & meter, but is Forbidden on Site 2
        var accTech = new TenantContextAccessor();
        accTech.SetContext(new TenantContext(tenantA.Id, tenantA.Slug, tenantA.DisplayName, techA.Id, techAM.Id, TenantMembershipRole.Member, TenantMembershipStatus.Active, now));
        await using var dbTech = CreateDbContext(accTech);
        var evalTech = new StubEvaluator(tenantA.Id, techA.Id, techAM.Id, TenantMembershipRole.Member);
        var siteAccessTech = new SiteAccessEvaluator(dbTech, evalTech, TimeProvider.System);
        var schedTech = new MaintenanceScheduleService(dbTech, evalTech, siteAccessTech, engine, TimeProvider.System, NullLogger<MaintenanceScheduleService>.Instance);
        var meterTech = new MeterReadingService(dbTech, evalTech, siteAccessTech, TimeProvider.System, NullLogger<MeterReadingService>.Instance);

        Assert.True((await schedTech.GetScheduleAsync(sched1.Id)).IsSuccess);
        Assert.Equal(MaintenanceOperationErrorKind.Forbidden, (await schedTech.GetScheduleAsync(sched2.Id)).ErrorKind);
        Assert.True((await meterTech.RecordMeterReadingAsync(asset1.Id, new RecordMeterReadingRequest(EquipmentMeterUnit.OperatingHours, EquipmentMeterReadingKind.Cumulative, 100m))).IsSuccess);
        Assert.Equal(MeterOperationErrorKind.Forbidden, (await meterTech.RecordMeterReadingAsync(asset2.Id, new RecordMeterReadingRequest(EquipmentMeterUnit.OperatingHours, EquipmentMeterReadingKind.Cumulative, 100m))).ErrorKind);

        // Revoke Site 1 assignment -> immediately Forbidden on Site 1
        var revoke = await siteAccessA.RevokeSiteAssignmentAsync(grant.Data!.Id);
        Assert.True(revoke.IsSuccess);

        Assert.Equal(MaintenanceOperationErrorKind.Forbidden, (await schedTech.GetScheduleAsync(sched1.Id)).ErrorKind);
        Assert.Equal(MeterOperationErrorKind.Forbidden, (await meterTech.RecordMeterReadingAsync(asset1.Id, new RecordMeterReadingRequest(EquipmentMeterUnit.OperatingHours, EquipmentMeterReadingKind.Cumulative, 120m))).ErrorKind);
    }

    [Fact]
    public async Task ConcurrentGenerationAndChecklistMutation_ProducesZeroDuplicatesAndPreservesSnapshot()
    {
        var now = new DateTime(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc);
        var tenant = Tenant.Create("pm-conc-org", "PM Conc Org", TenantStatus.Active);
        var owner = User.Create("pmconc-owner@example.com", "hash", UserStatus.Active, now);
        var ownerM = TenantMembership.Create(tenant.Id, owner.Id, TenantMembershipRole.Owner, TenantMembershipStatus.Active);

        using (var seed = CreateDbContext())
        {
            seed.Tenants.Add(tenant);
            seed.Users.Add(owner);
            using (seed.CreatePrivilegedTenantBypassScope("Seed PM concurrency test"))
            {
                seed.TenantMemberships.Add(ownerM);
                await seed.SaveChangesAsync();
            }
        }

        var acc = new TenantContextAccessor();
        acc.SetContext(new TenantContext(tenant.Id, tenant.Slug, tenant.DisplayName, owner.Id, ownerM.Id, TenantMembershipRole.Owner, TenantMembershipStatus.Active, now));
        await using var db = CreateDbContext(acc);
        var eval = new StubEvaluator(tenant.Id, owner.Id, ownerM.Id, TenantMembershipRole.Owner);
        var siteAccess = new SiteAccessEvaluator(db, eval, TimeProvider.System);
        var fac = new FacilityService(db, eval, siteAccess, TimeProvider.System, NullLogger<FacilityService>.Instance);
        var chk = new MaintenanceChecklistService(db, eval, TimeProvider.System);
        var engine = new CalendarRecurrenceEngine();
        var schedSvc = new MaintenanceScheduleService(db, eval, siteAccess, engine, TimeProvider.System, NullLogger<MaintenanceScheduleService>.Instance);

        var site = (await fac.CreateSiteAsync(new CreateSiteRequest("S1", "Site 1"))).Data!;
        var checklist = (await chk.CreateChecklistAsync(new CreateMaintenanceChecklistRequest(
            "Safety Checklist", "v1", "Original LOTO Rule",
            [new MaintenanceChecklistItemRequest("Original Step", "Step 1", true)]))).Data!;

        var utcNow = DateTime.UtcNow;
        var pastStart = new DateTime(utcNow.Year, utcNow.Month, utcNow.Day, utcNow.Hour, utcNow.Minute, 0, DateTimeKind.Utc).AddMinutes(-5);
        var sched = (await schedSvc.CreateScheduleAsync(new CreateMaintenanceScheduleRequest(
            "PM-CONC", "Concurrent Test Schedule", "Verify single WO", MaintenanceRecurrenceType.Calendar,
            site.Id, pastStart, ChecklistId: checklist.Id,
            CalendarRule: new CalendarRecurrenceRuleRequest(CalendarRecurrenceFrequency.Daily, TimeOfDayMinutes: pastStart.Hour * 60 + pastStart.Minute)))).Data!;

        async Task<ScheduleGenerationBatchResult> RunWithOwnScopeAsync()
        {
            var localAcc = new TenantContextAccessor();
            localAcc.SetContext(new TenantContext(tenant.Id, tenant.Slug, tenant.DisplayName, owner.Id, ownerM.Id, TenantMembershipRole.Owner, TenantMembershipStatus.Active, now));
            await using var localDb = CreateDbContext(localAcc);
            var localEval = new StubEvaluator(tenant.Id, owner.Id, ownerM.Id, TenantMembershipRole.Owner);
            var localSiteAccess = new SiteAccessEvaluator(localDb, localEval, TimeProvider.System);
            var localWo = new WorkOrderService(localDb, localEval, localSiteAccess, TimeProvider.System, NullLogger<WorkOrderService>.Instance);
            var localTeam = new TechnicianTeamService(localDb, localEval, localSiteAccess, TimeProvider.System);
            var localGen = new MaintenanceWorkOrderGenerator(localDb, localWo, engine, localTeam, localEval, localSiteAccess, TimeProvider.System, NullLogger<MaintenanceWorkOrderGenerator>.Instance);
            return await localGen.ProcessScheduleAsync(tenant.Id, sched.Id);
        }

        var results = await Task.WhenAll(RunWithOwnScopeAsync(), RunWithOwnScopeAsync());
        Assert.Equal(1, results.Sum(r => r.GeneratedCount));

        // Mutate checklist after WO generation and verify existing WO snapshot is unchanged
        var updatedChk = await chk.UpdateChecklistAsync(checklist.Id, new UpdateMaintenanceChecklistRequest(
            "Safety Checklist v2", checklist.Version, "v2", "Updated LOTO Rule",
            [new MaintenanceChecklistItemRequest("Updated Step", "Step 2", true)]));
        Assert.True(updatedChk.IsSuccess);

        var woId = results.SelectMany(r => r.GeneratedWorkOrderIds).Single();
        var woSvc = new WorkOrderService(db, eval, siteAccess, TimeProvider.System, NullLogger<WorkOrderService>.Instance);
        var wo = (await woSvc.GetWorkOrderAsync(woId)).Data!;
        Assert.Contains("Original Step", wo.ChecklistSnapshotJson);
        Assert.DoesNotContain("Updated Step", wo.ChecklistSnapshotJson);
        Assert.Equal("Original LOTO Rule", wo.SafetyGuidelines);
    }

    [Fact]
    public async Task SystemWorkerIdentity_CannotBypassRealRbacOrAcceptSpoofedSystemActor()
    {
        var now = new DateTime(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc);
        var tenant = Tenant.Create("pm-sys-neg", "PM Sys Neg", TenantStatus.Active);
        var humanUser = User.Create("pmsys-human@example.com", "hash", UserStatus.Active, now);
        var humanM = TenantMembership.Create(tenant.Id, humanUser.Id, TenantMembershipRole.Owner, TenantMembershipStatus.Active);

        using (var seed = CreateDbContext())
        {
            seed.Tenants.Add(tenant);
            seed.Users.Add(humanUser);
            using (seed.CreatePrivilegedTenantBypassScope("Seed worker negative security test"))
            {
                seed.TenantMemberships.Add(humanM);
                await seed.SaveChangesAsync();
            }
        }

        // 1. Even if a TenantContext is populated with PreventiveMaintenanceWorkerId, real TenantPermissionEvaluator MUST deny it
        var workerAccessor = new TenantContextAccessor();
        workerAccessor.SetContext(new TenantContext(
            tenant.Id, tenant.Slug, tenant.DisplayName,
            MaintenanceSystemActors.PreventiveMaintenanceWorkerId,
            MaintenanceSystemActors.PreventiveMaintenanceWorkerId,
            TenantMembershipRole.Owner, TenantMembershipStatus.Active, now));

        await using var db = CreateDbContext(workerAccessor);
        var realEvaluator = new TenantPermissionEvaluator(
            new HttpContextAccessor(),
            new NoOpAuthenticationService(),
            workerAccessor,
            db,
            TimeProvider.System,
            NullLogger<TenantPermissionEvaluator>.Instance);

        var rbacResult = await realEvaluator.EvaluateAsync(PermissionCatalog.Tenant.MaintenanceSchedulesManage, tenant.Id);
        Assert.False(rbacResult.IsAllowed);

        // 2. WorkOrderService.CreateFromMaintenanceScheduleAsync must reject any spoofed/human SystemActorUserId
        var stubEval = new StubEvaluator(tenant.Id, humanUser.Id, humanM.Id, TenantMembershipRole.Owner);
        var siteAccess = new SiteAccessEvaluator(db, stubEval, TimeProvider.System);
        var woSvc = new WorkOrderService(db, stubEval, siteAccess, TimeProvider.System, NullLogger<WorkOrderService>.Instance);

        var spoofed = await woSvc.CreateFromMaintenanceScheduleAsync(new CreatePreventiveWorkOrderCommand(
            tenant.Id,
            Guid.NewGuid(),
            Guid.NewGuid(),
            "PM:spoof",
            humanUser.Id,
            "Spoofed",
            "Attempt to impersonate system worker",
            WorkOrderCategory.General,
            WorkOrderPriority.Low,
            Guid.NewGuid(),
            null, null, null, null,
            now, now, null, null, null, null, null));

        Assert.False(spoofed.IsSuccess);
        Assert.Equal(WorkOrderOperationErrorKind.Forbidden, spoofed.ErrorKind);
    }

    private sealed class NoOpAuthenticationService : IAuthenticationService
    {
        public Task<AuthenticateResult> AuthenticateAsync(HttpContext context, string? scheme) =>
            Task.FromResult(AuthenticateResult.NoResult());
        public Task ChallengeAsync(HttpContext context, string? scheme, AuthenticationProperties? properties) => Task.CompletedTask;
        public Task ForbidAsync(HttpContext context, string? scheme, AuthenticationProperties? properties) => Task.CompletedTask;
        public Task SignInAsync(HttpContext context, string? scheme, System.Security.Claims.ClaimsPrincipal principal, AuthenticationProperties? properties) => Task.CompletedTask;
        public Task SignOutAsync(HttpContext context, string? scheme, AuthenticationProperties? properties) => Task.CompletedTask;
    }
}

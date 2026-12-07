namespace MaintenX.IntegrationTests;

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
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

public sealed class WorkOrderSafetyAcknowledgementIntegrationTests : IAsyncLifetime
{
    private readonly IConfiguration _configuration;
    private readonly string _adminConnectionString;
    private readonly string _testConnectionString;
    private string _databaseName = string.Empty;
    private string _isolatedConnectionString = string.Empty;

    public WorkOrderSafetyAcknowledgementIntegrationTests()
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
    public async Task SafetyAcknowledgement_EnforcesStartAndReassignmentAndRejectsStaleOrUnauthorizedAttempts()
    {
        var now = new DateTime(2026, 12, 7, 10, 0, 0, DateTimeKind.Utc);
        var tenant = Tenant.Create("saf-org", "Safety Org", TenantStatus.Active);
        var otherTenant = Tenant.Create("saf-other", "Other Org", TenantStatus.Active);
        var owner = User.Create("saf-owner@example.com", "hash", UserStatus.Active, now);
        var tech1 = User.Create("saf-tech1@example.com", "hash", UserStatus.Active, now);
        var tech2 = User.Create("saf-tech2@example.com", "hash", UserStatus.Active, now);
        var noSiteTech = User.Create("saf-nosite@example.com", "hash", UserStatus.Active, now);
        var otherOwner = User.Create("saf-otherowner@example.com", "hash", UserStatus.Active, now);

        var ownerM = TenantMembership.Create(tenant.Id, owner.Id, TenantMembershipRole.Owner, TenantMembershipStatus.Active);
        var tech1M = TenantMembership.Create(tenant.Id, tech1.Id, TenantMembershipRole.Member, TenantMembershipStatus.Active);
        var tech2M = TenantMembership.Create(tenant.Id, tech2.Id, TenantMembershipRole.Member, TenantMembershipStatus.Active);
        var noSiteM = TenantMembership.Create(tenant.Id, noSiteTech.Id, TenantMembershipRole.Member, TenantMembershipStatus.Active);
        var otherM = TenantMembership.Create(otherTenant.Id, otherOwner.Id, TenantMembershipRole.Owner, TenantMembershipStatus.Active);

        using (var seed = CreateDbContext())
        {
            seed.Tenants.AddRange(tenant, otherTenant);
            seed.Users.AddRange(owner, tech1, tech2, noSiteTech, otherOwner);
            using (seed.CreatePrivilegedTenantBypassScope("Seed safety ack test"))
            {
                seed.TenantMemberships.AddRange(ownerM, tech1M, tech2M, noSiteM, otherM);
                await seed.SaveChangesAsync();
            }
        }

        var accOwner = new TenantContextAccessor();
        accOwner.SetContext(new TenantContext(tenant.Id, tenant.Slug, tenant.DisplayName, owner.Id, ownerM.Id, TenantMembershipRole.Owner, TenantMembershipStatus.Active, now));
        await using var dbOwner = CreateDbContext(accOwner);
        var evalOwner = new StubEvaluator(tenant.Id, owner.Id, ownerM.Id, TenantMembershipRole.Owner);
        var siteAccessOwner = new SiteAccessEvaluator(dbOwner, evalOwner, TimeProvider.System);
        var facOwner = new FacilityService(dbOwner, evalOwner, siteAccessOwner, TimeProvider.System, NullLogger<FacilityService>.Instance);
        var woOwner = new WorkOrderService(dbOwner, evalOwner, siteAccessOwner, TimeProvider.System, NullLogger<WorkOrderService>.Instance);
        var teamOwner = new TechnicianTeamService(dbOwner, evalOwner, siteAccessOwner, TimeProvider.System);
        var engine = new CalendarRecurrenceEngine();
        var schedOwner = new MaintenanceScheduleService(dbOwner, evalOwner, siteAccessOwner, engine, TimeProvider.System, NullLogger<MaintenanceScheduleService>.Instance);
        var genOwner = new MaintenanceWorkOrderGenerator(dbOwner, woOwner, engine, teamOwner, evalOwner, siteAccessOwner, TimeProvider.System, NullLogger<MaintenanceWorkOrderGenerator>.Instance);

        var site = (await facOwner.CreateSiteAsync(new CreateSiteRequest("S1", "Plant 1"))).Data!;
        Assert.True((await siteAccessOwner.GrantSiteAssignmentAsync(new GrantSiteAssignmentRequest(tech1M.Id, site.Id))).IsSuccess);
        Assert.True((await siteAccessOwner.GrantSiteAssignmentAsync(new GrantSiteAssignmentRequest(tech2M.Id, site.Id))).IsSuccess);

        var team = (await teamOwner.CreateTeamAsync(new CreateTechnicianTeamRequest("Safety Team", null, site.Id))).Data!;
        Assert.True((await teamOwner.AddMemberAsync(team.Id, new AddTechnicianTeamMemberRequest(tech1M.Id, true))).IsSuccess);

        var utcNow = DateTime.UtcNow;
        var pastStart = new DateTime(utcNow.Year, utcNow.Month, utcNow.Day, utcNow.Hour, utcNow.Minute, 0, DateTimeKind.Utc).AddMinutes(-5);
        var sched = (await schedOwner.CreateScheduleAsync(new CreateMaintenanceScheduleRequest(
            "PM-SAF", "High Voltage Inspection", "Inspect switchgear", MaintenanceRecurrenceType.Calendar, site.Id, pastStart,
            SafetyGuidelines: "LOTO + Arc-flash PPE required", DefaultTechnicianTeamId: team.Id,
            CalendarRule: new CalendarRecurrenceRuleRequest(CalendarRecurrenceFrequency.Daily, TimeOfDayMinutes: pastStart.Hour * 60 + pastStart.Minute)))).Data!;

        var gen = await genOwner.ProcessScheduleAsync(tenant.Id, sched.Id);
        Assert.Equal(1, gen.GeneratedCount);
        var woId = gen.GeneratedWorkOrderIds[0];

        // Tech1 context
        var acc1 = new TenantContextAccessor();
        acc1.SetContext(new TenantContext(tenant.Id, tenant.Slug, tenant.DisplayName, tech1.Id, tech1M.Id, TenantMembershipRole.Member, TenantMembershipStatus.Active, now));
        await using var db1 = CreateDbContext(acc1);
        var eval1 = new StubEvaluator(tenant.Id, tech1.Id, tech1M.Id, TenantMembershipRole.Member);
        var wo1 = new WorkOrderService(db1, eval1, new SiteAccessEvaluator(db1, eval1, TimeProvider.System), TimeProvider.System, NullLogger<WorkOrderService>.Instance);

        var wo = (await wo1.GetWorkOrderAsync(woId)).Data!;

        // 1. Missing acknowledgement blocks StartWorkAsync
        var startBlocked = await wo1.StartWorkAsync(wo.Id, new WorkOrderActionVersionRequest(wo.Version));
        Assert.False(startBlocked.IsSuccess);
        Assert.Equal("SAFETY_ACKNOWLEDGEMENT_REQUIRED", startBlocked.ErrorCode);

        // 2. Stale hash rejected
        var staleAck = await wo1.AcknowledgeSafetyAsync(wo.Id, new AcknowledgeWorkOrderSafetyRequest(true, "0000STALEHASH"));
        Assert.False(staleAck.IsSuccess);
        Assert.Equal("STALE_SAFETY_SNAPSHOT", staleAck.ErrorCode);

        // 3. Cross-site technician rejected
        var accNoSite = new TenantContextAccessor();
        accNoSite.SetContext(new TenantContext(tenant.Id, tenant.Slug, tenant.DisplayName, noSiteTech.Id, noSiteM.Id, TenantMembershipRole.Member, TenantMembershipStatus.Active, now));
        await using var dbNoSite = CreateDbContext(accNoSite);
        var evalNoSite = new StubEvaluator(tenant.Id, noSiteTech.Id, noSiteM.Id, TenantMembershipRole.Member);
        var woNoSite = new WorkOrderService(dbNoSite, evalNoSite, new SiteAccessEvaluator(dbNoSite, evalNoSite, TimeProvider.System), TimeProvider.System, NullLogger<WorkOrderService>.Instance);
        Assert.Equal(WorkOrderOperationErrorKind.Forbidden, (await woNoSite.AcknowledgeSafetyAsync(wo.Id, new AcknowledgeWorkOrderSafetyRequest(true))).ErrorKind);

        // 4. Cross-tenant rejected
        var accOther = new TenantContextAccessor();
        accOther.SetContext(new TenantContext(otherTenant.Id, otherTenant.Slug, otherTenant.DisplayName, otherOwner.Id, otherM.Id, TenantMembershipRole.Owner, TenantMembershipStatus.Active, now));
        await using var dbOther = CreateDbContext(accOther);
        var evalOther = new StubEvaluator(otherTenant.Id, otherOwner.Id, otherM.Id, TenantMembershipRole.Owner);
        var woOther = new WorkOrderService(dbOther, evalOther, new SiteAccessEvaluator(dbOther, evalOther, TimeProvider.System), TimeProvider.System, NullLogger<WorkOrderService>.Instance);
        Assert.Equal(WorkOrderOperationErrorKind.NotFound, (await woOther.GetWorkOrderSafetyStatusAsync(wo.Id)).ErrorKind);

        // 5. Wrong/unassigned technician (tech2 before reassignment) rejected
        var acc2 = new TenantContextAccessor();
        acc2.SetContext(new TenantContext(tenant.Id, tenant.Slug, tenant.DisplayName, tech2.Id, tech2M.Id, TenantMembershipRole.Member, TenantMembershipStatus.Active, now));
        await using var db2 = CreateDbContext(acc2);
        var eval2 = new StubEvaluator(tenant.Id, tech2.Id, tech2M.Id, TenantMembershipRole.Member);
        var wo2 = new WorkOrderService(db2, eval2, new SiteAccessEvaluator(db2, eval2, TimeProvider.System), TimeProvider.System, NullLogger<WorkOrderService>.Instance);
        Assert.Equal(WorkOrderOperationErrorKind.Forbidden, (await wo2.AcknowledgeSafetyAsync(wo.Id, new AcknowledgeWorkOrderSafetyRequest(true))).ErrorKind);

        // 6. Tech1 acknowledges with valid hash -> StartWorkAsync succeeds
        var status1 = (await wo1.GetWorkOrderSafetyStatusAsync(wo.Id)).Data!;
        Assert.True(status1.RequiresAcknowledgement);
        Assert.False(status1.CurrentUserAcknowledged);
        Assert.True((await wo1.AcknowledgeSafetyAsync(wo.Id, new AcknowledgeWorkOrderSafetyRequest(true, status1.SafetySnapshotHash))).IsSuccess);

        // 7. Reassign to tech2 -> tech2 MUST acknowledge before completing/starting
        dbOwner.ChangeTracker.Clear();
        var reassigned = await woOwner.AssignWorkOrderAsync(wo.Id, new AssignWorkOrderRequest(tech2.Id, wo.Version));
        Assert.True(reassigned.IsSuccess);

        var tech2StartBlocked = await wo2.StartWorkAsync(wo.Id, new WorkOrderActionVersionRequest(reassigned.Data!.Version));
        Assert.Equal("SAFETY_ACKNOWLEDGEMENT_REQUIRED", tech2StartBlocked.ErrorCode);

        Assert.True((await wo2.AcknowledgeSafetyAsync(wo.Id, new AcknowledgeWorkOrderSafetyRequest(true))).IsSuccess);
        var tech2Started = await wo2.StartWorkAsync(wo.Id, new WorkOrderActionVersionRequest(reassigned.Data!.Version));
        Assert.True(tech2Started.IsSuccess);
    }
}

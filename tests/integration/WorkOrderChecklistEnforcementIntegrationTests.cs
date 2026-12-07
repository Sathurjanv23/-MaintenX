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

public sealed class WorkOrderChecklistEnforcementIntegrationTests : IAsyncLifetime
{
    private readonly IConfiguration _configuration;
    private readonly string _adminConnectionString;
    private readonly string _testConnectionString;
    private string _databaseName = string.Empty;
    private string _isolatedConnectionString = string.Empty;

    public WorkOrderChecklistEnforcementIntegrationTests()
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
    public async Task RequiredChecklistEnforcement_BlocksCompletionUntilRequiredItemsDoneAndPreservesHistoryOnReopen()
    {
        var now = new DateTime(2026, 12, 7, 10, 0, 0, DateTimeKind.Utc);
        var tenant = Tenant.Create("chk-org", "Checklist Org", TenantStatus.Active);
        var otherTenant = Tenant.Create("chk-other", "Other Org", TenantStatus.Active);
        var owner = User.Create("chk-owner@example.com", "hash", UserStatus.Active, now);
        var tech = User.Create("chk-tech@example.com", "hash", UserStatus.Active, now);
        var otherTech = User.Create("chk-othertech@example.com", "hash", UserStatus.Active, now);
        var otherTenantOwner = User.Create("chk-b@example.com", "hash", UserStatus.Active, now);

        var ownerM = TenantMembership.Create(tenant.Id, owner.Id, TenantMembershipRole.Owner, TenantMembershipStatus.Active);
        var techM = TenantMembership.Create(tenant.Id, tech.Id, TenantMembershipRole.Member, TenantMembershipStatus.Active);
        var otherTechM = TenantMembership.Create(tenant.Id, otherTech.Id, TenantMembershipRole.Member, TenantMembershipStatus.Active);
        var otherBM = TenantMembership.Create(otherTenant.Id, otherTenantOwner.Id, TenantMembershipRole.Owner, TenantMembershipStatus.Active);

        using (var seed = CreateDbContext())
        {
            seed.Tenants.AddRange(tenant, otherTenant);
            seed.Users.AddRange(owner, tech, otherTech, otherTenantOwner);
            using (seed.CreatePrivilegedTenantBypassScope("Seed checklist enforcement test"))
            {
                seed.TenantMemberships.AddRange(ownerM, techM, otherTechM, otherBM);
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
        var chkOwner = new MaintenanceChecklistService(dbOwner, evalOwner, TimeProvider.System);
        var teamOwner = new TechnicianTeamService(dbOwner, evalOwner, siteAccessOwner, TimeProvider.System);
        var engine = new CalendarRecurrenceEngine();
        var schedOwner = new MaintenanceScheduleService(dbOwner, evalOwner, siteAccessOwner, engine, TimeProvider.System, NullLogger<MaintenanceScheduleService>.Instance);
        var genOwner = new MaintenanceWorkOrderGenerator(dbOwner, woOwner, engine, teamOwner, evalOwner, siteAccessOwner, TimeProvider.System, NullLogger<MaintenanceWorkOrderGenerator>.Instance);

        var site = (await facOwner.CreateSiteAsync(new CreateSiteRequest("S1", "Main Plant"))).Data!;
        Assert.True((await siteAccessOwner.GrantSiteAssignmentAsync(new GrantSiteAssignmentRequest(techM.Id, site.Id))).IsSuccess);
        Assert.True((await siteAccessOwner.GrantSiteAssignmentAsync(new GrantSiteAssignmentRequest(otherTechM.Id, site.Id))).IsSuccess);

        // 1. Reactive work order without checklist still completes normally
        var reactive = (await woOwner.CreateWorkOrderAsync(new CreateWorkOrderRequest("Fix leak", "Pipe", WorkOrderCategory.Plumbing, WorkOrderPriority.Medium, site.Id))).Data!;
        reactive = (await woOwner.AssignWorkOrderAsync(reactive.Id, new AssignWorkOrderRequest(tech.Id, reactive.Version))).Data!;
        reactive = (await woOwner.StartWorkAsync(reactive.Id, new WorkOrderActionVersionRequest(reactive.Version))).Data!;
        var reactiveDone = await woOwner.SubmitResolutionAsync(reactive.Id, new SubmitWorkOrderResolutionRequest("Fixed", 30, 0, 0, reactive.Version));
        Assert.True(reactiveDone.IsSuccess);

        // 2. Preventive work order with 1 required item and 1 optional item
        var checklist = (await chkOwner.CreateChecklistAsync(new CreateMaintenanceChecklistRequest(
            "Safety & Filter", "PM", "Wear gloves",
            [
                new MaintenanceChecklistItemRequest("Verify breaker", "Confirm lock", true),
                new MaintenanceChecklistItemRequest("Clean label", null, false)
            ]))).Data!;
        var team = (await teamOwner.CreateTeamAsync(new CreateTechnicianTeamRequest("Maint", null, site.Id))).Data!;
        Assert.True((await teamOwner.AddMemberAsync(team.Id, new AddTechnicianTeamMemberRequest(techM.Id, true))).IsSuccess);

        var utcNow = DateTime.UtcNow;
        var pastStart = new DateTime(utcNow.Year, utcNow.Month, utcNow.Day, utcNow.Hour, utcNow.Minute, 0, DateTimeKind.Utc).AddMinutes(-5);
        var sched = (await schedOwner.CreateScheduleAsync(new CreateMaintenanceScheduleRequest(
            "PM-CHK", "Checklist PM", "Desc", MaintenanceRecurrenceType.Calendar, site.Id, pastStart,
            ChecklistId: checklist.Id, DefaultTechnicianTeamId: team.Id,
            CalendarRule: new CalendarRecurrenceRuleRequest(CalendarRecurrenceFrequency.Daily, TimeOfDayMinutes: pastStart.Hour * 60 + pastStart.Minute)))).Data!;

        var gen = await genOwner.ProcessScheduleAsync(tenant.Id, sched.Id);
        Assert.Equal(1, gen.GeneratedCount);
        var pmWoId = gen.GeneratedWorkOrderIds[0];

        // Tech starts work
        var accTech = new TenantContextAccessor();
        accTech.SetContext(new TenantContext(tenant.Id, tenant.Slug, tenant.DisplayName, tech.Id, techM.Id, TenantMembershipRole.Member, TenantMembershipStatus.Active, now));
        await using var dbTech = CreateDbContext(accTech);
        var evalTech = new StubEvaluator(tenant.Id, tech.Id, techM.Id, TenantMembershipRole.Member);
        var siteAccessTech = new SiteAccessEvaluator(dbTech, evalTech, TimeProvider.System);
        var woTech = new WorkOrderService(dbTech, evalTech, siteAccessTech, TimeProvider.System, NullLogger<WorkOrderService>.Instance);

        var pmWo = (await woTech.GetWorkOrderAsync(pmWoId)).Data!;
        Assert.True((await woTech.AcknowledgeSafetyAsync(pmWo.Id, new AcknowledgeWorkOrderSafetyRequest(true))).IsSuccess);
        pmWo = (await woTech.StartWorkAsync(pmWo.Id, new WorkOrderActionVersionRequest(pmWo.Version))).Data!;

        // Completion blocked while required checklist item is incomplete
        var blocked = await woTech.SubmitResolutionAsync(pmWo.Id, new SubmitWorkOrderResolutionRequest("Tried early", 15, 0, 0, pmWo.Version));
        Assert.False(blocked.IsSuccess);
        Assert.Equal("REQUIRED_CHECKLIST_INCOMPLETE", blocked.ErrorCode);

        // Unknown / fabricated key rejected
        var unknown = await woTech.UpsertWorkOrderChecklistItemAsync(pmWo.Id, new UpdateWorkOrderChecklistItemRequest("fabricated-key", true));
        Assert.False(unknown.IsSuccess);
        Assert.Equal("UNKNOWN_CHECKLIST_ITEM", unknown.ErrorCode);

        // Unassigned technician cannot mutate checklist items
        var accOther = new TenantContextAccessor();
        accOther.SetContext(new TenantContext(tenant.Id, tenant.Slug, tenant.DisplayName, otherTech.Id, otherTechM.Id, TenantMembershipRole.Member, TenantMembershipStatus.Active, now));
        await using var dbOther = CreateDbContext(accOther);
        var evalOther = new StubEvaluator(tenant.Id, otherTech.Id, otherTechM.Id, TenantMembershipRole.Member);
        var woOther = new WorkOrderService(dbOther, evalOther, new SiteAccessEvaluator(dbOther, evalOther, TimeProvider.System), TimeProvider.System, NullLogger<WorkOrderService>.Instance);
        var chkState = (await woTech.GetWorkOrderChecklistAsync(pmWo.Id)).Data!;
        var requiredKey = chkState.Items.Single(i => i.IsRequired).ChecklistItemKey;

        var unassignedAttempt = await woOther.UpsertWorkOrderChecklistItemAsync(pmWo.Id, new UpdateWorkOrderChecklistItemRequest(requiredKey, true));
        Assert.Equal(WorkOrderOperationErrorKind.Forbidden, unassignedAttempt.ErrorKind);

        // Cross-tenant cannot read or mutate checklist
        var accB = new TenantContextAccessor();
        accB.SetContext(new TenantContext(otherTenant.Id, otherTenant.Slug, otherTenant.DisplayName, otherTenantOwner.Id, otherBM.Id, TenantMembershipRole.Owner, TenantMembershipStatus.Active, now));
        await using var dbB = CreateDbContext(accB);
        var evalB = new StubEvaluator(otherTenant.Id, otherTenantOwner.Id, otherBM.Id, TenantMembershipRole.Owner);
        var woB = new WorkOrderService(dbB, evalB, new SiteAccessEvaluator(dbB, evalB, TimeProvider.System), TimeProvider.System, NullLogger<WorkOrderService>.Instance);
        Assert.Equal(WorkOrderOperationErrorKind.NotFound, (await woB.GetWorkOrderChecklistAsync(pmWo.Id)).ErrorKind);

        // Assigned tech completes required item (leaving optional item unchecked) -> completion succeeds
        var updatedItem = await woTech.UpsertWorkOrderChecklistItemAsync(pmWo.Id, new UpdateWorkOrderChecklistItemRequest(requiredKey, true, "Verified 0V"));
        Assert.True(updatedItem.IsSuccess);

        var completed = await woTech.SubmitResolutionAsync(pmWo.Id, new SubmitWorkOrderResolutionRequest("All checks passed", 45, 0, 0, pmWo.Version));
        Assert.True(completed.IsSuccess);

        // Verify, Close, Reopen -> checklist execution history preserved
        dbOwner.ChangeTracker.Clear();
        var verified = await woOwner.VerifyAndCloseAsync(pmWo.Id, new VerifyWorkOrderRequest(completed.Data!.Version, "Approved"));
        Assert.True(verified.IsSuccess, verified.ErrorMessage);
        var reopened = await woOwner.ReopenWorkOrderAsync(pmWo.Id, new WorkOrderReasonRequest(verified.Data!.Version, "Follow-up needed"));
        Assert.True(reopened.IsSuccess);

        var afterReopen = (await woTech.GetWorkOrderChecklistAsync(pmWo.Id)).Data!;
        Assert.True(afterReopen.Items.Single(i => i.IsRequired).IsCompleted);
        Assert.Equal("Verified 0V", afterReopen.Items.Single(i => i.IsRequired).ResponseValue);
    }
}

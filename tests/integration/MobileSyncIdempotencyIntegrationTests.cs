namespace MaintenX.IntegrationTests;

using System.Text.Json;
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

public sealed class MobileSyncIdempotencyIntegrationTests : IAsyncLifetime
{
    private readonly IConfiguration _configuration;
    private readonly string _adminConnectionString;
    private readonly string _testConnectionString;
    private string _databaseName = string.Empty;
    private string _isolatedConnectionString = string.Empty;

    public MobileSyncIdempotencyIntegrationTests()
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

    private static JsonElement ToJsonElement(object obj) =>
        JsonDocument.Parse(JsonSerializer.Serialize(obj)).RootElement.Clone();

    [Fact]
    public async Task MobileSyncBatch_ReplaysIdempotentlyDetectsConflictingPayloadAndEnforcesRevocation()
    {
        var now = new DateTime(2026, 12, 7, 15, 0, 0, DateTimeKind.Utc);
        var tenant = Tenant.Create("sync-org", "Sync Org", TenantStatus.Active);
        var owner = User.Create("sync-owner@example.com", "hash", UserStatus.Active, now);
        var tech = User.Create("sync-tech@example.com", "hash", UserStatus.Active, now);
        var ownerM = TenantMembership.Create(tenant.Id, owner.Id, TenantMembershipRole.Owner, TenantMembershipStatus.Active);
        var techM = TenantMembership.Create(tenant.Id, tech.Id, TenantMembershipRole.Member, TenantMembershipStatus.Active);

        using (var seed = CreateDbContext())
        {
            seed.Tenants.Add(tenant);
            seed.Users.AddRange(owner, tech);
            using (seed.CreatePrivilegedTenantBypassScope("Seed mobile sync test"))
            {
                seed.TenantMemberships.AddRange(ownerM, techM);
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
        var grant = (await siteAccessOwner.GrantSiteAssignmentAsync(new GrantSiteAssignmentRequest(techM.Id, site.Id))).Data!;
        var checklist = (await chkOwner.CreateChecklistAsync(new CreateMaintenanceChecklistRequest(
            "Sync PM", "Desc", "Wear PPE",
            [new MaintenanceChecklistItemRequest("Inspect seal", null, true)]))).Data!;
        var team = (await teamOwner.CreateTeamAsync(new CreateTechnicianTeamRequest("Team", null, site.Id))).Data!;
        await teamOwner.AddMemberAsync(team.Id, new AddTechnicianTeamMemberRequest(techM.Id, true));

        var utcNow = DateTime.UtcNow;
        var pastStart = new DateTime(utcNow.Year, utcNow.Month, utcNow.Day, utcNow.Hour, utcNow.Minute, 0, DateTimeKind.Utc).AddMinutes(-5);
        var sched = (await schedOwner.CreateScheduleAsync(new CreateMaintenanceScheduleRequest(
            "PM-SYNC", "Sync Test PM", "Desc", MaintenanceRecurrenceType.Calendar, site.Id, pastStart,
            ChecklistId: checklist.Id, DefaultTechnicianTeamId: team.Id,
            CalendarRule: new CalendarRecurrenceRuleRequest(CalendarRecurrenceFrequency.Daily, TimeOfDayMinutes: pastStart.Hour * 60 + pastStart.Minute)))).Data!;

        var gen = await genOwner.ProcessScheduleAsync(tenant.Id, sched.Id);
        var woId = gen.GeneratedWorkOrderIds[0];

        var accTech = new TenantContextAccessor();
        accTech.SetContext(new TenantContext(tenant.Id, tenant.Slug, tenant.DisplayName, tech.Id, techM.Id, TenantMembershipRole.Member, TenantMembershipStatus.Active, now));
        await using var dbTech = CreateDbContext(accTech);
        var evalTech = new StubEvaluator(tenant.Id, tech.Id, techM.Id, TenantMembershipRole.Member);
        var woTech = new WorkOrderService(dbTech, evalTech, new SiteAccessEvaluator(dbTech, evalTech, TimeProvider.System), TimeProvider.System, NullLogger<WorkOrderService>.Instance);
        var syncTech = new MobileSyncService(dbTech, evalTech, woTech, TimeProvider.System);

        var wo = (await woTech.GetWorkOrderAsync(woId)).Data!;
        var chk = (await woTech.GetWorkOrderChecklistAsync(woId)).Data!;
        var itemKey = chk.Items.Single().ChecklistItemKey;

        // 1. Ordered offline batch: AcknowledgeSafety -> StartWork -> UpsertChecklistItem -> SubmitResolution
        var batch = new MobileSyncBatchRequest(
        [
            new MobileSyncOperationRequest("idem-saf-1", wo.Id, MobileSyncOperationType.AcknowledgeSafety, wo.Version, ToJsonElement(new { isConfirmed = true })),
            new MobileSyncOperationRequest("idem-start-1", wo.Id, MobileSyncOperationType.StartWork, wo.Version, ToJsonElement(new { })),
            new MobileSyncOperationRequest("idem-chk-1", wo.Id, MobileSyncOperationType.UpsertChecklistItem, wo.Version + 1, ToJsonElement(new { checklistItemKey = itemKey, isCompleted = true, responseValue = "OK", expectedVersion = 0 })),
            new MobileSyncOperationRequest("idem-comp-1", wo.Id, MobileSyncOperationType.SubmitResolution, wo.Version + 1, ToJsonElement(new { resolutionSummary = "Synced offline", laborMinutes = 25, laborCost = 0, partsCost = 0, expectedVersion = wo.Version + 1 }))
        ]);

        var res1 = await syncTech.ProcessBatchAsync(batch);
        Assert.True(res1.IsSuccess);
        Assert.All(res1.Data!.Outcomes, o => Assert.Equal("Acknowledged", o.Status));
        Assert.All(res1.Data.Outcomes, o => Assert.False(o.Replayed));

        // 2. Duplicate replay returns Replayed: true
        var replay = await syncTech.ProcessBatchAsync(batch);
        Assert.True(replay.IsSuccess);
        Assert.All(replay.Data!.Outcomes, o => Assert.True(o.Replayed));

        // 3. Reusing same idempotencyKey with different payload returns IDEMPOTENCY_PAYLOAD_CONFLICT
        var conflictBatch = new MobileSyncBatchRequest(
        [
            new MobileSyncOperationRequest("idem-comp-1", wo.Id, MobileSyncOperationType.SubmitResolution, wo.Version + 1, ToJsonElement(new { resolutionSummary = "TAMPERED", laborMinutes = 999, laborCost = 0, partsCost = 0, expectedVersion = wo.Version + 1 }))
        ]);
        var conflictRes = await syncTech.ProcessBatchAsync(conflictBatch);
        Assert.Equal("Conflict", conflictRes.Data!.Outcomes[0].Status);
        Assert.Equal("IDEMPOTENCY_PAYLOAD_CONFLICT", conflictRes.Data.Outcomes[0].ErrorCode);

        // 4. Revoke site access -> new sync operation fails closed
        Assert.True((await siteAccessOwner.RevokeSiteAssignmentAsync(grant.Id)).IsSuccess);
        var revokedRes = await syncTech.ProcessBatchAsync(new MobileSyncBatchRequest(
        [
            new MobileSyncOperationRequest("idem-revoked-1", wo.Id, MobileSyncOperationType.PutOnHold, wo.Version + 2, ToJsonElement(new { reason = "Should fail" }))
        ]));
        Assert.Equal("Rejected", revokedRes.Data!.Outcomes[0].Status);
    }
}

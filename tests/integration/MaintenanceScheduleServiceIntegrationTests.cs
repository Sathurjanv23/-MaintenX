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
using MaintenX.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

public sealed class MaintenanceScheduleServiceIntegrationTests : IAsyncLifetime
{
    private readonly IConfiguration _configuration;
    private readonly string _adminConnectionString;
    private readonly string _testConnectionString;
    private string _databaseName = string.Empty;
    private string _isolatedConnectionString = string.Empty;

    public MaintenanceScheduleServiceIntegrationTests()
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
    public async Task ScheduleCrudLifecyclePreviewAndSiteAuthorization_EnforcedEndToEnd()
    {
        var now = new DateTime(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc);
        var tenant = Tenant.Create("pm-svc-org", "PM Svc Org", TenantStatus.Active);
        var owner = User.Create("pm-owner@example.com", "hash", UserStatus.Active, now);
        var member = User.Create("pm-member@example.com", "hash", UserStatus.Active, now);
        var ownerM = TenantMembership.Create(tenant.Id, owner.Id, TenantMembershipRole.Owner, TenantMembershipStatus.Active);
        var memberM = TenantMembership.Create(tenant.Id, member.Id, TenantMembershipRole.Member, TenantMembershipStatus.Active);

        using (var seed = CreateDbContext())
        {
            seed.Tenants.Add(tenant);
            seed.Users.AddRange(owner, member);
            using (seed.CreatePrivilegedTenantBypassScope("Seed PM service test"))
            {
                seed.TenantMemberships.AddRange(ownerM, memberM);
                await seed.SaveChangesAsync();
            }
        }

        var ownerAccessor = new TenantContextAccessor();
        ownerAccessor.SetContext(new TenantContext(tenant.Id, tenant.Slug, tenant.DisplayName, owner.Id, ownerM.Id, TenantMembershipRole.Owner, TenantMembershipStatus.Active, now));
        using var ownerDb = CreateDbContext(ownerAccessor);

        var ownerEval = new StubEvaluator(tenant.Id, owner.Id, ownerM.Id, TenantMembershipRole.Owner);
        var siteAccess = new SiteAccessEvaluator(ownerDb, ownerEval, TimeProvider.System);
        var facSvc = new FacilityService(ownerDb, ownerEval, siteAccess, TimeProvider.System, NullLogger<FacilityService>.Instance);
        var engine = new CalendarRecurrenceEngine();
        var ownerSchedSvc = new MaintenanceScheduleService(ownerDb, ownerEval, siteAccess, engine, TimeProvider.System, NullLogger<MaintenanceScheduleService>.Instance);

        var site1 = (await facSvc.CreateSiteAsync(new CreateSiteRequest("S1", "Site 1"))).Data!;
        var site2 = (await facSvc.CreateSiteAsync(new CreateSiteRequest("S2", "Site 2"))).Data!;
        Assert.True((await siteAccess.GrantSiteAssignmentAsync(new GrantSiteAssignmentRequest(memberM.Id, site1.Id))).IsSuccess);

        var s1 = await ownerSchedSvc.CreateScheduleAsync(new CreateMaintenanceScheduleRequest(
            "PM-S1", "Site 1 Monthly", "Inspect", MaintenanceRecurrenceType.Calendar, site1.Id, now,
            CalendarRule: new CalendarRecurrenceRuleRequest(CalendarRecurrenceFrequency.Monthly, DayOfMonth: 15)));
        Assert.True(s1.IsSuccess, s1.ErrorMessage);

        var s2 = await ownerSchedSvc.CreateScheduleAsync(new CreateMaintenanceScheduleRequest(
            "PM-S2", "Site 2 Weekly", "Inspect", MaintenanceRecurrenceType.Calendar, site2.Id, now,
            CalendarRule: new CalendarRecurrenceRuleRequest(CalendarRecurrenceFrequency.Weekly, DaysOfWeekMask: CalendarRecurrenceRule.BuildDaysOfWeekMask([DayOfWeek.Monday]))));
        Assert.True(s2.IsSuccess, s2.ErrorMessage);

        var preview = await ownerSchedSvc.PreviewUpcomingAsync(s1.Data!.Id, 3);
        Assert.True(preview.IsSuccess);
        Assert.Equal(3, preview.Data!.Count);

        var paused = await ownerSchedSvc.PauseScheduleAsync(s1.Data.Id, s1.Data.Version);
        Assert.True(paused.IsSuccess);
        Assert.Equal("Paused", paused.Data!.Status);

        var resumed = await ownerSchedSvc.ResumeScheduleAsync(s1.Data.Id, paused.Data.Version);
        Assert.True(resumed.IsSuccess);
        Assert.Equal("Active", resumed.Data!.Status);

        // Member can read Site 1 schedule, cannot read Site 2 schedule, cannot manage schedules (403)
        var memberAccessor = new TenantContextAccessor();
        memberAccessor.SetContext(new TenantContext(tenant.Id, tenant.Slug, tenant.DisplayName, member.Id, memberM.Id, TenantMembershipRole.Member, TenantMembershipStatus.Active, now));
        using var memberDb = CreateDbContext(memberAccessor);
        var memberEval = new StubEvaluator(tenant.Id, member.Id, memberM.Id, TenantMembershipRole.Member);
        var memberSchedSvc = new MaintenanceScheduleService(memberDb, memberEval, new SiteAccessEvaluator(memberDb, memberEval, TimeProvider.System), engine, TimeProvider.System, NullLogger<MaintenanceScheduleService>.Instance);

        var memberList = await memberSchedSvc.ListSchedulesAsync(new MaintenanceScheduleQueryParameters());
        Assert.True(memberList.IsSuccess);
        Assert.Single(memberList.Data!.Items);
        Assert.Equal(s1.Data.Id, memberList.Data.Items[0].Id);

        var crossGet = await memberSchedSvc.GetScheduleAsync(s2.Data!.Id);
        Assert.Equal(MaintenanceOperationErrorKind.Forbidden, crossGet.ErrorKind);

        var memberCreate = await memberSchedSvc.CreateScheduleAsync(new CreateMaintenanceScheduleRequest(
            "PM-NOPE", "Denied", "Desc", MaintenanceRecurrenceType.Calendar, site1.Id, now,
            CalendarRule: new CalendarRecurrenceRuleRequest(CalendarRecurrenceFrequency.Daily)));
        Assert.Equal(MaintenanceOperationErrorKind.Forbidden, memberCreate.ErrorKind);
    }
}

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
using MaintenX.Api.Domain.Tenants;
using MaintenX.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

public sealed class ChecklistsAndTeamsIntegrationTests : IAsyncLifetime
{
    private readonly IConfiguration _configuration;
    private readonly string _adminConnectionString;
    private readonly string _testConnectionString;
    private string _databaseName = string.Empty;
    private string _isolatedConnectionString = string.Empty;

    public ChecklistsAndTeamsIntegrationTests()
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
    public async Task Checklists_Snapshot_And_TeamEligibilityRevalidation_WorkEndToEnd()
    {
        var now = DateTime.UtcNow;
        var tenant = Tenant.Create("chk-team-org", "Checklist Team Org", TenantStatus.Active);
        var owner = User.Create("ct-owner@example.com", "hash", UserStatus.Active, now);
        var tech = User.Create("ct-tech@example.com", "hash", UserStatus.Active, now);
        var ownerM = TenantMembership.Create(tenant.Id, owner.Id, TenantMembershipRole.Owner, TenantMembershipStatus.Active);
        var techM = TenantMembership.Create(tenant.Id, tech.Id, TenantMembershipRole.Member, TenantMembershipStatus.Active);

        using (var seed = CreateDbContext())
        {
            seed.Tenants.Add(tenant);
            seed.Users.AddRange(owner, tech);
            using (seed.CreatePrivilegedTenantBypassScope("Seed checklist/team test"))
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
        var chkSvc = new MaintenanceChecklistService(db, eval, TimeProvider.System);
        var teamSvc = new TechnicianTeamService(db, eval, siteAccess, TimeProvider.System);

        var site = (await facSvc.CreateSiteAsync(new CreateSiteRequest("S1", "Site 1"))).Data!;
        var grant = await siteAccess.GrantSiteAssignmentAsync(new GrantSiteAssignmentRequest(techM.Id, site.Id));
        Assert.True(grant.IsSuccess);

        var chk = await chkSvc.CreateChecklistAsync(new CreateMaintenanceChecklistRequest(
            "Boiler Safety",
            "Annual check",
            "Shut off gas valve before opening",
            [new MaintenanceChecklistItemRequest("Inspect burner", "Look for soot", true)]));
        Assert.True(chk.IsSuccess, chk.ErrorMessage);

        var entity = await db.MaintenanceChecklists.Include(c => c.Items).FirstAsync(c => c.Id == chk.Data!.Id);
        var snapshotJson = MaintenanceChecklistService.BuildChecklistSnapshotJson(entity);
        Assert.Contains("Inspect burner", snapshotJson);

        var team = (await teamSvc.CreateTeamAsync(new CreateTechnicianTeamRequest("Boiler Crew", null, site.Id))).Data!;
        var addRes = await teamSvc.AddMemberAsync(team.Id, new AddTechnicianTeamMemberRequest(techM.Id, IsLead: true));
        Assert.True(addRes.IsSuccess, addRes.ErrorMessage);

        var resolved = await teamSvc.ResolveEligibleDefaultAssigneeAsync(tenant.Id, site.Id, team.Id, null);
        Assert.Equal(tech.Id, resolved.AssignedUserId);
        Assert.Equal(team.Id, resolved.AssignedTeamId);

        // Revoke site access -> team eligibility revalidation drops tech cleanly instead of assigning unauthorized user
        Assert.True((await siteAccess.RevokeSiteAssignmentAsync(grant.Data!.Id)).IsSuccess);
        var afterRevoke = await teamSvc.ResolveEligibleDefaultAssigneeAsync(tenant.Id, site.Id, team.Id, tech.Id);
        Assert.Null(afterRevoke.AssignedUserId);
        Assert.NotNull(afterRevoke.Warning);
    }
}

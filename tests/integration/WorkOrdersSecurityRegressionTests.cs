namespace MaintenX.IntegrationTests;

using MaintenX.Api.Application.Authorization.Contracts;
using MaintenX.Api.Application.Authorization.Services;
using MaintenX.Api.Application.Facilities.Contracts;
using MaintenX.Api.Application.Facilities.Services;
using MaintenX.Api.Application.Tenancy.Context;
using MaintenX.Api.Application.WorkOrders.Contracts;
using MaintenX.Api.Application.WorkOrders.Services;
using MaintenX.Api.Domain.Auth;
using MaintenX.Api.Domain.Authorization;
using MaintenX.Api.Domain.Tenants;
using MaintenX.Api.Domain.WorkOrders;
using MaintenX.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

public sealed class WorkOrdersSecurityRegressionTests : IAsyncLifetime
{
    private readonly IConfiguration _configuration;
    private readonly string _adminConnectionString;
    private readonly string _testConnectionString;
    private string _databaseName = string.Empty;
    private string _isolatedConnectionString = string.Empty;

    public WorkOrdersSecurityRegressionTests()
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
                var options = new DbContextOptionsBuilder<MaintenXDbContext>().UseNpgsql(conn).Options;
                using var context = new MaintenXDbContext(options);
                await context.Database.MigrateAsync();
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
    public async Task CrossSiteAccess_RevokedAssignment_AndFacilityArchiveGuard_EnforcedStrictly()
    {
        var now = DateTime.UtcNow;
        var tenantA = Tenant.Create("wo-reg-a", "WO Reg A", TenantStatus.Active);
        var tenantB = Tenant.Create("wo-reg-b", "WO Reg B", TenantStatus.Active);
        var ownerA = User.Create("owner-a@reg.test", "hash", UserStatus.Active, now);
        var techA = User.Create("tech-a@reg.test", "hash", UserStatus.Active, now);
        var ownerB = User.Create("owner-b@reg.test", "hash", UserStatus.Active, now);
        var ownerAM = TenantMembership.Create(tenantA.Id, ownerA.Id, TenantMembershipRole.Owner, TenantMembershipStatus.Active);
        var techAM = TenantMembership.Create(tenantA.Id, techA.Id, TenantMembershipRole.Member, TenantMembershipStatus.Active);
        var ownerBM = TenantMembership.Create(tenantB.Id, ownerB.Id, TenantMembershipRole.Owner, TenantMembershipStatus.Active);

        using (var seed = CreateDbContext())
        {
            seed.Users.AddRange(ownerA, techA, ownerB);
            seed.Tenants.AddRange(tenantA, tenantB);
            using (var bypass = seed.CreatePrivilegedTenantBypassScope("Seed regression users/memberships"))
            {
                seed.TenantMemberships.AddRange(ownerAM, techAM, ownerBM);
                await seed.SaveChangesAsync();
            }
        }

        var accessorA = new TenantContextAccessor();
        accessorA.SetContext(new TenantContext(tenantA.Id, tenantA.Slug, tenantA.DisplayName, ownerA.Id, ownerAM.Id, TenantMembershipRole.Owner, TenantMembershipStatus.Active, now));

        using var dbA = CreateDbContext(accessorA);
        var ownerEvalA = new StubEvaluator(tenantA.Id, ownerA.Id, ownerAM.Id, TenantMembershipRole.Owner);
        var techEvalA = new StubEvaluator(tenantA.Id, techA.Id, techAM.Id, TenantMembershipRole.Member);
        var siteAccessA = new SiteAccessEvaluator(dbA, ownerEvalA, TimeProvider.System);
        var facSvcA = new FacilityService(dbA, ownerEvalA, siteAccessA, TimeProvider.System, NullLogger<FacilityService>.Instance);
        var ownerWoA = new WorkOrderService(dbA, ownerEvalA, siteAccessA, TimeProvider.System, NullLogger<WorkOrderService>.Instance);
        var techWoA = new WorkOrderService(dbA, techEvalA, siteAccessA, TimeProvider.System, NullLogger<WorkOrderService>.Instance);

        var site1 = (await facSvcA.CreateSiteAsync(new CreateSiteRequest("S1", "Site 1"))).Data!;
        var site2 = (await facSvcA.CreateSiteAsync(new CreateSiteRequest("S2", "Site 2"))).Data!;

        // Grant techA access to site1 only
        var grant1 = await siteAccessA.GrantSiteAssignmentAsync(new GrantSiteAssignmentRequest(techAM.Id, site1.Id));
        Assert.True(grant1.IsSuccess);

        var woSite1 = (await ownerWoA.CreateWorkOrderAsync(new CreateWorkOrderRequest("Site1 Issue", "Desc", WorkOrderCategory.Safety, WorkOrderPriority.Emergency, site1.Id))).Data!;
        var woSite2 = (await ownerWoA.CreateWorkOrderAsync(new CreateWorkOrderRequest("Site2 Issue", "Desc", WorkOrderCategory.Safety, WorkOrderPriority.Low, site2.Id))).Data!;

        // TechA can read site1 work order, but list excludes site2 and GetWorkOrderAsync on site2 returns Forbidden
        var techList = await techWoA.ListWorkOrdersAsync(new WorkOrderQueryParameters());
        Assert.True(techList.IsSuccess);
        Assert.Single(techList.Data!.Items);
        Assert.Equal(woSite1.Id, techList.Data.Items[0].Id);

        var techSite2Get = await techWoA.GetWorkOrderAsync(woSite2.Id);
        Assert.Equal(WorkOrderOperationErrorKind.Forbidden, techSite2Get.ErrorKind);

        // Site1 cannot be archived while woSite1 is active
        var site1ArchiveBlocked = await facSvcA.ArchiveSiteAsync(site1.Id, site1.Version);
        Assert.Equal(409, site1ArchiveBlocked.StatusCode);
        Assert.Equal("ACTIVE_WORK_ORDERS_EXIST", site1ArchiveBlocked.ErrorCode);

        // Revoking site1 assignment immediately blocks techA from site1
        var revoke = await siteAccessA.RevokeSiteAssignmentAsync(grant1.Data!.Id);
        Assert.True(revoke.IsSuccess);
        var techSite1AfterRevoke = await techWoA.GetWorkOrderAsync(woSite1.Id);
        Assert.Equal(WorkOrderOperationErrorKind.Forbidden, techSite1AfterRevoke.ErrorKind);

        // Cross-tenant isolation: Tenant B cannot see Tenant A's work orders
        var accessorB = new TenantContextAccessor();
        accessorB.SetContext(new TenantContext(tenantB.Id, tenantB.Slug, tenantB.DisplayName, ownerB.Id, ownerBM.Id, TenantMembershipRole.Owner, TenantMembershipStatus.Active, now));
        using var dbB = CreateDbContext(accessorB);
        var ownerEvalB = new StubEvaluator(tenantB.Id, ownerB.Id, ownerBM.Id, TenantMembershipRole.Owner);
        var woSvcB = new WorkOrderService(dbB, ownerEvalB, new SiteAccessEvaluator(dbB, ownerEvalB, TimeProvider.System), TimeProvider.System, NullLogger<WorkOrderService>.Instance);
        var crossGet = await woSvcB.GetWorkOrderAsync(woSite1.Id);
        Assert.Equal(WorkOrderOperationErrorKind.NotFound, crossGet.ErrorKind);
    }
}

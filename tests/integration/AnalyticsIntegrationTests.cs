namespace MaintenX.IntegrationTests;

using MaintenX.Api.Application.Analytics.Contracts;
using MaintenX.Api.Application.Analytics.Services;
using MaintenX.Api.Application.Authorization.Contracts;
using MaintenX.Api.Application.Authorization.Services;
using MaintenX.Api.Application.Facilities.Contracts;
using MaintenX.Api.Application.Facilities.Services;
using MaintenX.Api.Application.Notifications.Services;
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

public sealed class AnalyticsIntegrationTests : IAsyncLifetime
{
    private readonly IConfiguration _configuration;
    private readonly string _adminConnectionString;
    private readonly string _testConnectionString;
    private string _databaseName = string.Empty;
    private string _isolatedConnectionString = string.Empty;

    public AnalyticsIntegrationTests()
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
    public async Task Analytics_EnforcesSiteIsolationTenantBoundaryCostRbacAndCsvFormulaEscaping()
    {
        var now = DateTime.UtcNow;
        var tenantA = Tenant.Create("ana-org-a", "Analytics Org A", TenantStatus.Active);
        var tenantB = Tenant.Create("ana-org-b", "Analytics Org B", TenantStatus.Active);
        var ownerA = User.Create("ana-owner@example.com", "hash", UserStatus.Active, now);
        var memberA = User.Create("ana-member@example.com", "hash", UserStatus.Active, now);
        var ownerB = User.Create("ana-owner-b@example.com", "hash", UserStatus.Active, now);

        var ownerAM = TenantMembership.Create(tenantA.Id, ownerA.Id, TenantMembershipRole.Owner, TenantMembershipStatus.Active);
        var memberAM = TenantMembership.Create(tenantA.Id, memberA.Id, TenantMembershipRole.Member, TenantMembershipStatus.Active);
        var ownerBM = TenantMembership.Create(tenantB.Id, ownerB.Id, TenantMembershipRole.Owner, TenantMembershipStatus.Active);

        await using (var seed = CreateDbContext())
        {
            seed.Tenants.AddRange(tenantA, tenantB);
            seed.Users.AddRange(ownerA, memberA, ownerB);
            using (seed.CreatePrivilegedTenantBypassScope("Seed analytics integration test"))
            {
                seed.TenantMemberships.AddRange(ownerAM, memberAM, ownerBM);
                await seed.SaveChangesAsync();
            }
        }

        // Tenant A owner creates Site 1 and Site 2 + WorkOrders
        var accOwnerA = new TenantContextAccessor();
        accOwnerA.SetContext(new TenantContext(tenantA.Id, tenantA.Slug, tenantA.DisplayName, ownerA.Id, ownerAM.Id, TenantMembershipRole.Owner, TenantMembershipStatus.Active, now));
        await using var dbOwnerA = CreateDbContext(accOwnerA);
        var evalOwnerA = new StubEvaluator(tenantA.Id, ownerA.Id, ownerAM.Id, TenantMembershipRole.Owner);
        var siteAccessA = new SiteAccessEvaluator(dbOwnerA, evalOwnerA, TimeProvider.System);
        var facA = new FacilityService(dbOwnerA, evalOwnerA, siteAccessA, TimeProvider.System, NullLogger<FacilityService>.Instance);
        var woSvcA = new WorkOrderService(dbOwnerA, evalOwnerA, siteAccessA, TimeProvider.System, NullLogger<WorkOrderService>.Instance, new NotificationOutboxWriter(dbOwnerA));

        var site1 = (await facA.CreateSiteAsync(new CreateSiteRequest("ANA-S1", "Site One", null, null, null, null, null))).Data!.Id;
        var site2 = (await facA.CreateSiteAsync(new CreateSiteRequest("ANA-S2", "Site Two", null, null, null, null, null))).Data!.Id;
        await siteAccessA.GrantSiteAssignmentAsync(new GrantSiteAssignmentRequest(memberAM.Id, site1));

        // Site 1 WO with formula-like title
        await woSvcA.CreateWorkOrderAsync(new CreateWorkOrderRequest(
            "=SUM(1,2) Chiller", "Site 1 issue", WorkOrderCategory.Hvac, WorkOrderPriority.High, site1, null, null, null, null, null, null, null));
        // Site 2 WO (inaccessible to Member)
        await woSvcA.CreateWorkOrderAsync(new CreateWorkOrderRequest(
            "Site 2 Boiler", "Site 2 issue", WorkOrderCategory.Mechanical, WorkOrderPriority.Emergency, site2, null, null, null, null, null, null, null));

        // Tenant B owner creates Site B + WO (cross-tenant isolation check)
        var accOwnerB = new TenantContextAccessor();
        accOwnerB.SetContext(new TenantContext(tenantB.Id, tenantB.Slug, tenantB.DisplayName, ownerB.Id, ownerBM.Id, TenantMembershipRole.Owner, TenantMembershipStatus.Active, now));
        await using var dbOwnerB = CreateDbContext(accOwnerB);
        var evalOwnerB = new StubEvaluator(tenantB.Id, ownerB.Id, ownerBM.Id, TenantMembershipRole.Owner);
        var siteAccessB = new SiteAccessEvaluator(dbOwnerB, evalOwnerB, TimeProvider.System);
        var facB = new FacilityService(dbOwnerB, evalOwnerB, siteAccessB, TimeProvider.System, NullLogger<FacilityService>.Instance);
        var woSvcB = new WorkOrderService(dbOwnerB, evalOwnerB, siteAccessB, TimeProvider.System, NullLogger<WorkOrderService>.Instance, new NotificationOutboxWriter(dbOwnerB));
        var siteB = (await facB.CreateSiteAsync(new CreateSiteRequest("ANA-SB", "Tenant B Site", null, null, null, null, null))).Data!.Id;
        await woSvcB.CreateWorkOrderAsync(new CreateWorkOrderRequest(
            "Tenant B Fault", "Should never leak", WorkOrderCategory.Safety, WorkOrderPriority.Emergency, siteB, null, null, null, null, null, null, null));

        var filter = new AnalyticsQueryFilter(now.AddDays(-1), now.AddDays(1));

        // 1. Owner A sees both Site 1 and Site 2 (total 2), never Tenant B
        var analyticsOwnerA = new AnalyticsQueryService(dbOwnerA, evalOwnerA, siteAccessA, TimeProvider.System);
        var ownerOverview = await analyticsOwnerA.GetOverviewAsync(filter);
        Assert.True(ownerOverview.IsSuccess);
        Assert.Equal(2, ownerOverview.Data!.TotalWorkOrders);

        var ownerCsv = await analyticsOwnerA.ExportWorkOrdersCsvAsync(filter);
        Assert.True(ownerCsv.IsSuccess);
        Assert.Contains("'=SUM(1", ownerCsv.Data!);
        Assert.DoesNotContain("Tenant B Fault", ownerCsv.Data!);

        // 2. Member A sees ONLY Site 1 (total 1), denied on Site 2, denied on Costs & CSV
        var accMemberA = new TenantContextAccessor();
        accMemberA.SetContext(new TenantContext(tenantA.Id, tenantA.Slug, tenantA.DisplayName, memberA.Id, memberAM.Id, TenantMembershipRole.Member, TenantMembershipStatus.Active, now));
        await using var dbMemberA = CreateDbContext(accMemberA);
        var evalMemberA = new StubEvaluator(tenantA.Id, memberA.Id, memberAM.Id, TenantMembershipRole.Member);
        var siteAccessMemberA = new SiteAccessEvaluator(dbMemberA, evalMemberA, TimeProvider.System);
        var analyticsMemberA = new AnalyticsQueryService(dbMemberA, evalMemberA, siteAccessMemberA, TimeProvider.System);

        var memberOverview = await analyticsMemberA.GetOverviewAsync(filter);
        Assert.True(memberOverview.IsSuccess);
        Assert.Equal(1, memberOverview.Data!.TotalWorkOrders);

        var memberSite2 = await analyticsMemberA.GetOverviewAsync(filter with { SiteId = site2 });
        Assert.False(memberSite2.IsSuccess);
        Assert.Equal(AnalyticsOperationErrorKind.Forbidden, memberSite2.ErrorKind);

        var memberCosts = await analyticsMemberA.GetCostsAsync(filter);
        Assert.False(memberCosts.IsSuccess);
        Assert.Equal(AnalyticsOperationErrorKind.Forbidden, memberCosts.ErrorKind);

        var memberCsv = await analyticsMemberA.ExportWorkOrdersCsvAsync(filter);
        Assert.False(memberCsv.IsSuccess);
        Assert.Equal(AnalyticsOperationErrorKind.Forbidden, memberCsv.ErrorKind);
    }
}

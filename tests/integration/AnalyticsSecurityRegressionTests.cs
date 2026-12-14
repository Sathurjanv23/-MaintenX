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

public sealed class AnalyticsSecurityRegressionTests : IAsyncLifetime
{
    private readonly IConfiguration _configuration;
    private readonly string _adminConnectionString;
    private readonly string _testConnectionString;
    private string _databaseName = string.Empty;
    private string _isolatedConnectionString = string.Empty;

    public AnalyticsSecurityRegressionTests()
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
    public async Task DateRangeBoundsEmptyTenantAndRevokedSiteAssignmentAreEnforced()
    {
        var now = DateTime.UtcNow;
        var tenant = Tenant.Create("ana-sec-org", "Analytics Sec Org", TenantStatus.Active);
        var owner = User.Create("ana-sec-owner@example.com", "hash", UserStatus.Active, now);
        var member = User.Create("ana-sec-member@example.com", "hash", UserStatus.Active, now);
        var ownerM = TenantMembership.Create(tenant.Id, owner.Id, TenantMembershipRole.Owner, TenantMembershipStatus.Active);
        var memberM = TenantMembership.Create(tenant.Id, member.Id, TenantMembershipRole.Member, TenantMembershipStatus.Active);

        await using (var seed = CreateDbContext())
        {
            seed.Tenants.Add(tenant);
            seed.Users.AddRange(owner, member);
            using (seed.CreatePrivilegedTenantBypassScope("Seed analytics security regression test"))
            {
                seed.TenantMemberships.AddRange(ownerM, memberM);
                await seed.SaveChangesAsync();
            }
        }

        var accOwner = new TenantContextAccessor();
        accOwner.SetContext(new TenantContext(tenant.Id, tenant.Slug, tenant.DisplayName, owner.Id, ownerM.Id, TenantMembershipRole.Owner, TenantMembershipStatus.Active, now));
        await using var dbOwner = CreateDbContext(accOwner);
        var evalOwner = new StubEvaluator(tenant.Id, owner.Id, ownerM.Id, TenantMembershipRole.Owner);
        var siteAccessOwner = new SiteAccessEvaluator(dbOwner, evalOwner, TimeProvider.System);
        var ownerAnalytics = new AnalyticsQueryService(dbOwner, evalOwner, siteAccessOwner, TimeProvider.System);

        // 1. Invalid date range (> 366 days or inverted)
        var inverted = await ownerAnalytics.GetOverviewAsync(new AnalyticsQueryFilter(now, now.AddDays(-1)));
        Assert.False(inverted.IsSuccess);
        Assert.Equal(AnalyticsOperationErrorKind.Validation, inverted.ErrorKind);

        var tooWide = await ownerAnalytics.GetOverviewAsync(new AnalyticsQueryFilter(now.AddDays(-400), now));
        Assert.False(tooWide.IsSuccess);
        Assert.Equal(AnalyticsOperationErrorKind.Validation, tooWide.ErrorKind);

        // 2. Empty tenant -> null rates, 0 totals
        var emptyRes = await ownerAnalytics.GetOverviewAsync(new AnalyticsQueryFilter(now.AddDays(-7), now));
        Assert.True(emptyRes.IsSuccess);
        Assert.Equal(0, emptyRes.Data!.TotalWorkOrders);
        Assert.Null(emptyRes.Data.SlaCompliancePercent);
        Assert.Null(emptyRes.Data.MeanTimeToResolutionHours);

        // 3. Create site, grant assignment, create WO, then revoke assignment
        var fac = new FacilityService(dbOwner, evalOwner, siteAccessOwner, TimeProvider.System, NullLogger<FacilityService>.Instance);
        var woSvc = new WorkOrderService(dbOwner, evalOwner, siteAccessOwner, TimeProvider.System, NullLogger<WorkOrderService>.Instance, new NotificationOutboxWriter(dbOwner));
        var siteId = (await fac.CreateSiteAsync(new CreateSiteRequest("SEC-A1", "Sec Site", null, null, null, null, null))).Data!.Id;
        var assignment = (await siteAccessOwner.GrantSiteAssignmentAsync(new GrantSiteAssignmentRequest(memberM.Id, siteId))).Data!;
        await woSvc.CreateWorkOrderAsync(new CreateWorkOrderRequest(
            "Leak Check", "Pipe leak", WorkOrderCategory.Plumbing, WorkOrderPriority.High, siteId, null, null, null, null, null, null, null));

        var accMember = new TenantContextAccessor();
        accMember.SetContext(new TenantContext(tenant.Id, tenant.Slug, tenant.DisplayName, member.Id, memberM.Id, TenantMembershipRole.Member, TenantMembershipStatus.Active, now));
        await using var dbMember = CreateDbContext(accMember);
        var evalMember = new StubEvaluator(tenant.Id, member.Id, memberM.Id, TenantMembershipRole.Member);
        var siteAccessMember = new SiteAccessEvaluator(dbMember, evalMember, TimeProvider.System);
        var memberAnalytics = new AnalyticsQueryService(dbMember, evalMember, siteAccessMember, TimeProvider.System);

        var beforeRevoke = await memberAnalytics.GetOverviewAsync(new AnalyticsQueryFilter(now.AddDays(-1), now.AddDays(1), siteId));
        Assert.True(beforeRevoke.IsSuccess);
        Assert.Equal(1, beforeRevoke.Data!.TotalWorkOrders);

        // Revoke assignment
        await siteAccessOwner.RevokeSiteAssignmentAsync(assignment.Id);

        var afterRevokeExplicit = await memberAnalytics.GetOverviewAsync(new AnalyticsQueryFilter(now.AddDays(-1), now.AddDays(1), siteId));
        Assert.False(afterRevokeExplicit.IsSuccess);
        Assert.Equal(AnalyticsOperationErrorKind.Forbidden, afterRevokeExplicit.ErrorKind);

        var afterRevokeAll = await memberAnalytics.GetOverviewAsync(new AnalyticsQueryFilter(now.AddDays(-1), now.AddDays(1)));
        Assert.True(afterRevokeAll.IsSuccess);
        Assert.Equal(0, afterRevokeAll.Data!.TotalWorkOrders);
    }
}

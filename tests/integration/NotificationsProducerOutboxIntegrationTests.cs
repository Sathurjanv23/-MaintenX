namespace MaintenX.IntegrationTests;

using MaintenX.Api.Application.Authorization.Contracts;
using MaintenX.Api.Application.Authorization.Services;
using MaintenX.Api.Application.Facilities.Contracts;
using MaintenX.Api.Application.Facilities.Services;
using MaintenX.Api.Application.Notifications.Contracts;
using MaintenX.Api.Application.Notifications.Services;
using MaintenX.Api.Application.Tenancy.Context;
using MaintenX.Api.Application.WorkOrders.Contracts;
using MaintenX.Api.Application.WorkOrders.Services;
using MaintenX.Api.Domain.Auth;
using MaintenX.Api.Domain.Authorization;
using MaintenX.Api.Domain.Notifications;
using MaintenX.Api.Domain.Tenants;
using MaintenX.Api.Domain.WorkOrders;
using MaintenX.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

public sealed class NotificationsProducerOutboxIntegrationTests : IAsyncLifetime
{
    private readonly IConfiguration _configuration;
    private readonly string _adminConnectionString;
    private readonly string _testConnectionString;
    private string _databaseName = string.Empty;
    private string _isolatedConnectionString = string.Empty;

    public NotificationsProducerOutboxIntegrationTests()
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
    public async Task WorkOrderMutations_PersistAtomicOutboxEventsAndRespectTransactionRollback()
    {
        var now = new DateTime(2026, 12, 10, 17, 30, 0, DateTimeKind.Utc);
        var tenant = Tenant.Create("prod-notif", "Producer Org", TenantStatus.Active);
        var owner = User.Create("prod-owner@example.com", "hash", UserStatus.Active, now);
        var tech = User.Create("prod-tech@example.com", "hash", UserStatus.Active, now);
        var ownerM = TenantMembership.Create(tenant.Id, owner.Id, TenantMembershipRole.Owner, TenantMembershipStatus.Active);
        var techM = TenantMembership.Create(tenant.Id, tech.Id, TenantMembershipRole.Member, TenantMembershipStatus.Active);

        using (var seed = CreateDbContext())
        {
            seed.Tenants.Add(tenant);
            seed.Users.AddRange(owner, tech);
            using (seed.CreatePrivilegedTenantBypassScope("Seed producer outbox test"))
            {
                seed.TenantMemberships.AddRange(ownerM, techM);
                await seed.SaveChangesAsync();
            }
        }

        var accOwner = new TenantContextAccessor();
        accOwner.SetContext(new TenantContext(tenant.Id, tenant.Slug, tenant.DisplayName, owner.Id, ownerM.Id, TenantMembershipRole.Owner, TenantMembershipStatus.Active, now));
        await using var dbOwner = CreateDbContext(accOwner);
        var evalOwner = new StubEvaluator(tenant.Id, owner.Id, ownerM.Id, TenantMembershipRole.Owner);
        var siteAccess = new SiteAccessEvaluator(dbOwner, evalOwner, TimeProvider.System);
        var fac = new FacilityService(dbOwner, evalOwner, siteAccess, TimeProvider.System, NullLogger<FacilityService>.Instance);
        var outboxWriter = new NotificationOutboxWriter(dbOwner);
        var woSvc = new WorkOrderService(dbOwner, evalOwner, siteAccess, TimeProvider.System, NullLogger<WorkOrderService>.Instance, outboxWriter);

        var siteId = (await fac.CreateSiteAsync(new CreateSiteRequest("PROD-S1", "Producer Site", null, null, null, null, null))).Data!.Id;
        await siteAccess.GrantSiteAssignmentAsync(new GrantSiteAssignmentRequest(techM.Id, siteId));

        var wo = (await woSvc.CreateWorkOrderAsync(new CreateWorkOrderRequest(
            "Boiler Leak", "Inspect boiler", WorkOrderCategory.Mechanical, WorkOrderPriority.High, siteId, null, null, null, null, null, null, null))).Data!;

        var assignRes = await woSvc.AssignWorkOrderAsync(wo.Id, new AssignWorkOrderRequest(tech.Id, wo.Version));
        Assert.True(assignRes.IsSuccess);

        var events = await dbOwner.NotificationOutboxEvents.AsNoTracking()
            .Where(e => e.ResourceId == wo.Id)
            .ToListAsync();
        Assert.Single(events);
        Assert.Equal(NotificationEventTypes.WorkOrderAssigned, events[0].EventType);
        Assert.Equal(NotificationOutboxStatus.Pending, events[0].Status);

        // Verify transaction rollback discards outbox event
        await using (var tx = await dbOwner.Database.BeginTransactionAsync())
        {
            var cancelRes = await woSvc.CancelWorkOrderAsync(wo.Id, new WorkOrderReasonRequest(assignRes.Data!.Version, "Test rollback"));
            Assert.True(cancelRes.IsSuccess);
            await tx.RollbackAsync();
        }

        var eventsAfterRollback = await dbOwner.NotificationOutboxEvents.AsNoTracking()
            .Where(e => e.ResourceId == wo.Id)
            .ToListAsync();
        Assert.Single(eventsAfterRollback);
        Assert.DoesNotContain(eventsAfterRollback, e => e.EventType == NotificationEventTypes.WorkOrderCancelled);
    }
}

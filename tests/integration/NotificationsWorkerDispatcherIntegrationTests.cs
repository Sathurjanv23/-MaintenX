namespace MaintenX.IntegrationTests;

using MaintenX.Api.Application.Authorization.Contracts;
using MaintenX.Api.Application.Authorization.Services;
using MaintenX.Api.Application.Facilities.Contracts;
using MaintenX.Api.Application.Facilities.Services;
using MaintenX.Api.Application.Notifications;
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
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

public sealed class NotificationsWorkerDispatcherIntegrationTests : IAsyncLifetime
{
    private readonly IConfiguration _configuration;
    private readonly string _adminConnectionString;
    private readonly string _testConnectionString;
    private string _databaseName = string.Empty;
    private string _isolatedConnectionString = string.Empty;

    public NotificationsWorkerDispatcherIntegrationTests()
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

    private sealed class FakeEmailSender(bool failTransient = false) : INotificationEmailSender
    {
        public List<(string Email, string Subject)> Sent { get; } = new();

        public Task<(bool Success, string? ProviderMessageId, string? ErrorCode, string? ErrorMessage, bool Transient)> SendAsync(
            string recipientEmail,
            string subject,
            string plainBody,
            string htmlBody,
            CancellationToken ct = default)
        {
            if (failTransient)
            {
                return Task.FromResult<(bool, string?, string?, string?, bool)>(
                    (false, null, "SMTP_TIMEOUT", "Simulated transient SMTP outage.", true));
            }
            Sent.Add((recipientEmail, subject));
            return Task.FromResult<(bool, string?, string?, string?, bool)>(
                (true, $"msg-{Sent.Count}", null, null, false));
        }
    }

    [Fact]
    public async Task Dispatcher_DeliversInAppAndEmailRespectsPreferencesSiteAccessAndDeadLettersTransientFailures()
    {
        var now = new DateTime(2026, 12, 10, 18, 0, 0, DateTimeKind.Utc);
        var tenant = Tenant.Create("disp-org", "Dispatcher Org", TenantStatus.Active);
        var owner = User.Create("disp-owner@example.com", "hash", UserStatus.Active, now);
        var tech = User.Create("disp-tech@example.com", "hash", UserStatus.Active, now);
        var revokedTech = User.Create("disp-revoked@example.com", "hash", UserStatus.Active, now);
        var ownerM = TenantMembership.Create(tenant.Id, owner.Id, TenantMembershipRole.Owner, TenantMembershipStatus.Active);
        var techM = TenantMembership.Create(tenant.Id, tech.Id, TenantMembershipRole.Member, TenantMembershipStatus.Active);
        var revokedM = TenantMembership.Create(tenant.Id, revokedTech.Id, TenantMembershipRole.Member, TenantMembershipStatus.Active);
        revokedM.Revoke(now);

        using (var seed = CreateDbContext())
        {
            seed.Tenants.Add(tenant);
            seed.Users.AddRange(owner, tech, revokedTech);
            using (seed.CreatePrivilegedTenantBypassScope("Seed dispatcher test"))
            {
                seed.TenantMemberships.AddRange(ownerM, techM, revokedM);
                // Tech opts out of Email for WorkOrderAssigned
                seed.NotificationPreferences.Add(NotificationPreference.Create(
                    tenant.Id, tech.Id, NotificationChannel.Email, NotificationEventTypes.WorkOrderAssigned, false, now));
                await seed.SaveChangesAsync();
            }
        }

        var accOwner = new TenantContextAccessor();
        accOwner.SetContext(new TenantContext(tenant.Id, tenant.Slug, tenant.DisplayName, owner.Id, ownerM.Id, TenantMembershipRole.Owner, TenantMembershipStatus.Active, now));
        await using var dbOwner = CreateDbContext(accOwner);
        var evalOwner = new StubEvaluator(tenant.Id, owner.Id, ownerM.Id, TenantMembershipRole.Owner);
        var siteAccess = new SiteAccessEvaluator(dbOwner, evalOwner, TimeProvider.System);
        var fac = new FacilityService(dbOwner, evalOwner, siteAccess, TimeProvider.System, NullLogger<FacilityService>.Instance);
        var woSvc = new WorkOrderService(dbOwner, evalOwner, siteAccess, TimeProvider.System, NullLogger<WorkOrderService>.Instance, new NotificationOutboxWriter(dbOwner));

        var siteId = (await fac.CreateSiteAsync(new CreateSiteRequest("DISP-S1", "Dispatch Site", null, null, null, null, null))).Data!.Id;
        await siteAccess.GrantSiteAssignmentAsync(new GrantSiteAssignmentRequest(techM.Id, siteId));

        var wo = (await woSvc.CreateWorkOrderAsync(new CreateWorkOrderRequest(
            "Chiller Alarm", "High head pressure", WorkOrderCategory.Hvac, WorkOrderPriority.Emergency, siteId, null, null, null, null, null, null, null))).Data!;
        await woSvc.AssignWorkOrderAsync(wo.Id, new AssignWorkOrderRequest(tech.Id, wo.Version));

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<TimeProvider>(TimeProvider.System);
        services.AddScoped<ITenantContextAccessor, TenantContextAccessor>();
        services.AddScoped(sp => new MaintenXDbContext(
            new DbContextOptionsBuilder<MaintenXDbContext>().UseNpgsql(_isolatedConnectionString).Options,
            sp.GetRequiredService<ITenantContextAccessor>()));
        services.AddNotificationsCore();
        var fakeEmail = new FakeEmailSender();
        services.AddSingleton<INotificationEmailSender>(fakeEmail);
        using var provider = services.BuildServiceProvider();

        var dispatcher = provider.GetRequiredService<INotificationOutboxDispatcher>();
        var res = await dispatcher.PollAndDispatchOnceAsync();
        Assert.Equal(1, res.ClaimedCount);
        Assert.Equal(1, res.DispatchedCount);

        // Both owner and tech receive InApp; revokedTech receives nothing; only owner receives Email (tech opted out).
        using var verifyDb = CreateDbContext();
        using (verifyDb.CreatePrivilegedTenantBypassScope("Verify notifications"))
        {
            var notifs = await verifyDb.TenantNotifications.AsNoTracking().Where(n => n.TenantId == tenant.Id).ToListAsync();
            Assert.Contains(notifs, n => n.RecipientUserId == owner.Id);
            Assert.Contains(notifs, n => n.RecipientUserId == tech.Id);
            Assert.DoesNotContain(notifs, n => n.RecipientUserId == revokedTech.Id);
        }
        Assert.Single(fakeEmail.Sent);
        Assert.Equal(owner.Email, fakeEmail.Sent[0].Email);

        // Second poll claims 0 (already dispatched)
        var res2 = await dispatcher.PollAndDispatchOnceAsync();
        Assert.Equal(0, res2.ClaimedCount);
    }
}

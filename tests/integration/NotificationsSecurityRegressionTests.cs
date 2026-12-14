namespace MaintenX.IntegrationTests;

using System.Collections.Concurrent;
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

public sealed class NotificationsSecurityRegressionTests : IAsyncLifetime
{
    private readonly IConfiguration _configuration;
    private readonly string _adminConnectionString;
    private readonly string _testConnectionString;
    private string _databaseName = string.Empty;
    private string _isolatedConnectionString = string.Empty;

    public NotificationsSecurityRegressionTests()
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

    private sealed class ThreadSafeFakeEmailSender : INotificationEmailSender
    {
        public ConcurrentBag<(string Email, string Subject)> Sent { get; } = new();

        public Task<(bool Success, string? ProviderMessageId, string? ErrorCode, string? ErrorMessage, bool Transient)> SendAsync(
            string recipientEmail,
            string subject,
            string plainBody,
            string htmlBody,
            CancellationToken ct = default)
        {
            Sent.Add((recipientEmail, subject));
            return Task.FromResult<(bool, string?, string?, string?, bool)>(
                (true, $"msg-{Sent.Count}", null, null, false));
        }
    }

    private ServiceProvider BuildWorkerProvider(INotificationEmailSender emailSender)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<TimeProvider>(TimeProvider.System);
        services.AddScoped<ITenantContextAccessor, TenantContextAccessor>();
        services.AddScoped(sp => new MaintenXDbContext(
            new DbContextOptionsBuilder<MaintenXDbContext>().UseNpgsql(_isolatedConnectionString).Options,
            sp.GetRequiredService<ITenantContextAccessor>()));
        services.AddNotificationsCore();
        services.AddSingleton<INotificationEmailSender>(emailSender);
        return services.BuildServiceProvider();
    }

    [Fact]
    public async Task ConcurrentWorkersClaimOnceAndMembershipRevocationBeforeDispatchSuppressesDelivery()
    {
        var now = new DateTime(2026, 12, 13, 3, 30, 0, DateTimeKind.Utc);
        var tenant = Tenant.Create("sec-notif-org", "Security Notifications Org", TenantStatus.Active);
        var owner = User.Create("sec-owner@example.com", "hash", UserStatus.Active, now);
        var tech = User.Create("sec-tech@example.com", "hash", UserStatus.Active, now);
        var ownerM = TenantMembership.Create(tenant.Id, owner.Id, TenantMembershipRole.Owner, TenantMembershipStatus.Active);
        var techM = TenantMembership.Create(tenant.Id, tech.Id, TenantMembershipRole.Member, TenantMembershipStatus.Active);

        await using (var seed = CreateDbContext())
        {
            seed.Tenants.Add(tenant);
            seed.Users.AddRange(owner, tech);
            using (seed.CreatePrivilegedTenantBypassScope("Seed security regression test"))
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
        var woSvc = new WorkOrderService(dbOwner, evalOwner, siteAccess, TimeProvider.System, NullLogger<WorkOrderService>.Instance, new NotificationOutboxWriter(dbOwner));

        var siteId = (await fac.CreateSiteAsync(new CreateSiteRequest("SEC-S1", "Security Site", null, null, null, null, null))).Data!.Id;
        await siteAccess.GrantSiteAssignmentAsync(new GrantSiteAssignmentRequest(techM.Id, siteId));

        var wo = (await woSvc.CreateWorkOrderAsync(new CreateWorkOrderRequest(
            "Panel Overheat", "Thermal alarm triggered", WorkOrderCategory.Electrical, WorkOrderPriority.Emergency, siteId, null, null, null, null, null, null, null))).Data!;
        await woSvc.AssignWorkOrderAsync(wo.Id, new AssignWorkOrderRequest(tech.Id, wo.Version));

        // Revoke technician membership AFTER enqueue and BEFORE dispatch
        await using (var revokeDb = CreateDbContext())
        using (revokeDb.CreatePrivilegedTenantBypassScope("Revoke membership before dispatch"))
        {
            var persisted = await revokeDb.TenantMemberships.FirstAsync(m => m.Id == techM.Id);
            persisted.Revoke(now.AddMinutes(1));
            await revokeDb.SaveChangesAsync();
        }

        var emailSender = new ThreadSafeFakeEmailSender();
        using var workerA = BuildWorkerProvider(emailSender);
        using var workerB = BuildWorkerProvider(emailSender);

        var dA = workerA.GetRequiredService<INotificationOutboxDispatcher>();
        var dB = workerB.GetRequiredService<INotificationOutboxDispatcher>();

        var results = await Task.WhenAll(dA.PollAndDispatchOnceAsync(), dB.PollAndDispatchOnceAsync());
        Assert.Equal(1, results.Sum(r => r.ClaimedCount));
        Assert.Equal(1, results.Sum(r => r.DispatchedCount));

        await using var verifyDb = CreateDbContext();
        using (verifyDb.CreatePrivilegedTenantBypassScope("Verify deduplicated and revocation-safe delivery"))
        {
            var notifs = await verifyDb.TenantNotifications.AsNoTracking()
                .Where(n => n.TenantId == tenant.Id)
                .ToListAsync();

            Assert.Single(notifs, n => n.RecipientUserId == owner.Id);
            Assert.DoesNotContain(notifs, n => n.RecipientUserId == tech.Id);
        }

        Assert.Single(emailSender.Sent);
        Assert.Equal(owner.Email, emailSender.Sent.Single().Email);
    }

    [Fact]
    public async Task CrossTenantAdminCannotRequeueDeadLetteredOutboxEvent()
    {
        var tenantA = Guid.NewGuid();
        var tenantB = Guid.NewGuid();
        var adminB = Guid.NewGuid();
        var now = DateTime.UtcNow;

        var deadOutboxA = NotificationOutboxEvent.Create(
            tenantA, NotificationEventTypes.WorkOrderAssigned, 1,
            $"cross-dead-{Guid.NewGuid():N}", null, "WorkOrder", Guid.NewGuid(), "{}", null, now, 1);
        deadOutboxA.RecordFailure("SMTP_DOWN", now, now.AddMinutes(1));

        await using (var seed = CreateDbContext())
        using (seed.CreatePrivilegedTenantBypassScope("Seed cross-tenant dead letter test"))
        {
            seed.NotificationOutboxEvents.Add(deadOutboxA);
            await seed.SaveChangesAsync();
        }

        var accB = new TenantContextAccessor();
        accB.SetContext(new TenantContext(tenantB, "tenant-b", "Tenant B", adminB, Guid.NewGuid(), TenantMembershipRole.Administrator, TenantMembershipStatus.Active, now));
        await using var dbB = CreateDbContext(accB);
        var svcB = new NotificationInboxService(
            new StubEvaluator(tenantB, adminB, Guid.NewGuid(), TenantMembershipRole.Administrator),
            dbB,
            TimeProvider.System);

        var res = await svcB.RequeueDeadLetterAsync(deadOutboxA.Id);
        Assert.False(res.IsSuccess);
        Assert.Equal(NotificationOperationErrorKind.NotFound, res.ErrorKind);

        await using var verifyDb = CreateDbContext();
        using (verifyDb.CreatePrivilegedTenantBypassScope("Verify tenant A dead-letter unchanged"))
        {
            var persisted = await verifyDb.NotificationOutboxEvents.AsNoTracking().FirstAsync(e => e.Id == deadOutboxA.Id);
            Assert.Equal(NotificationOutboxStatus.DeadLettered, persisted.Status);
        }
    }
}

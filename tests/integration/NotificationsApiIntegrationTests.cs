namespace MaintenX.IntegrationTests;

using MaintenX.Api.Application.Authorization.Contracts;
using MaintenX.Api.Application.Authorization.Services;
using MaintenX.Api.Application.Notifications.Contracts;
using MaintenX.Api.Application.Notifications.Services;
using MaintenX.Api.Application.Tenancy.Context;
using MaintenX.Api.Domain.Authorization;
using MaintenX.Api.Domain.Notifications;
using MaintenX.Api.Domain.Tenants;
using MaintenX.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Xunit;

public sealed class NotificationsApiIntegrationTests : IAsyncLifetime
{
    private readonly IConfiguration _configuration;
    private readonly string _adminConnectionString;
    private readonly string _testConnectionString;
    private string _databaseName = string.Empty;
    private string _isolatedConnectionString = string.Empty;

    public NotificationsApiIntegrationTests()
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

    private MaintenXDbContext CreateTenantDbContext(Guid tenantId, Guid userId, Guid membershipId, TenantMembershipRole role)
    {
        var accessor = new TenantContextAccessor();
        accessor.SetContext(new TenantContext(
            tenantId,
            $"org-{tenantId:N}"[..16],
            "Test Org",
            userId,
            membershipId,
            role,
            TenantMembershipStatus.Active,
            DateTime.UtcNow));
        return CreateDbContext(accessor);
    }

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
    public async Task InboxListUnreadCountMarkReadAndCrossUserTenantIsolationWork()
    {
        var tenantA = Guid.NewGuid();
        var tenantB = Guid.NewGuid();
        var userA = Guid.NewGuid();
        var userB = Guid.NewGuid();
        var now = DateTime.UtcNow;

        var outboxA1 = NotificationOutboxEvent.Create(
            tenantA, NotificationEventTypes.WorkOrderAssigned, 1,
            $"inbox-a1-{Guid.NewGuid():N}", null, "WorkOrder", Guid.NewGuid(), "{}", null, now, 3);
        var outboxA2 = NotificationOutboxEvent.Create(
            tenantA, NotificationEventTypes.WorkOrderStarted, 1,
            $"inbox-a2-{Guid.NewGuid():N}", null, "WorkOrder", Guid.NewGuid(), "{}", null, now, 3);
        var outboxB1 = NotificationOutboxEvent.Create(
            tenantB, NotificationEventTypes.WorkOrderAssigned, 1,
            $"inbox-b1-{Guid.NewGuid():N}", null, "WorkOrder", Guid.NewGuid(), "{}", null, now, 3);

        await using (var db = CreateDbContext())
        using (db.CreatePrivilegedTenantBypassScope("Seed notifications API inbox test"))
        {
            db.NotificationOutboxEvents.AddRange(outboxA1, outboxA2, outboxB1);
            db.TenantNotifications.AddRange(
                TenantNotification.Create(
                    tenantA, userA, null, outboxA1.Id,
                    NotificationEventTypes.WorkOrderAssigned, "Info",
                    "WO-1 Assigned", "Pump repair assigned.", "WorkOrder", outboxA1.ResourceId, now.AddMinutes(-5)),
                TenantNotification.Create(
                    tenantA, userA, null, outboxA2.Id,
                    NotificationEventTypes.WorkOrderStarted, "Info",
                    "WO-1 Started", "Technician started work.", "WorkOrder", outboxA2.ResourceId, now.AddMinutes(-2)),
                TenantNotification.Create(
                    tenantA, userB, null, outboxA1.Id,
                    NotificationEventTypes.WorkOrderAssigned, "Info",
                    "WO-2 Assigned", "User B notification.", "WorkOrder", outboxA1.ResourceId, now.AddMinutes(-1)),
                TenantNotification.Create(
                    tenantB, userA, null, outboxB1.Id,
                    NotificationEventTypes.WorkOrderAssigned, "Info",
                    "WO-3 Tenant B", "Other tenant notification.", "WorkOrder", outboxB1.ResourceId, now));
            await db.SaveChangesAsync();
        }

        await using var userADb = CreateTenantDbContext(tenantA, userA, Guid.NewGuid(), TenantMembershipRole.Member);
        var userAService = new NotificationInboxService(
            new StubEvaluator(tenantA, userA, Guid.NewGuid(), TenantMembershipRole.Member),
            userADb,
            TimeProvider.System);

        var listRes = await userAService.ListAsync();
        Assert.True(listRes.IsSuccess);
        Assert.Equal(2, listRes.Data!.TotalCount);
        Assert.Equal(2, listRes.Data.UnreadCount);
        Assert.Equal("WO-1 Started", listRes.Data.Items[0].Title);

        var userANotifId = listRes.Data.Items[0].Id;

        // Cross-user isolation: User B cannot see or mark User A's notification read
        await using var userBDb = CreateTenantDbContext(tenantA, userB, Guid.NewGuid(), TenantMembershipRole.Owner);
        var userBService = new NotificationInboxService(
            new StubEvaluator(tenantA, userB, Guid.NewGuid(), TenantMembershipRole.Owner),
            userBDb,
            TimeProvider.System);

        var crossUserMark = await userBService.MarkReadAsync(userANotifId);
        Assert.False(crossUserMark.IsSuccess);
        Assert.Equal(NotificationOperationErrorKind.NotFound, crossUserMark.ErrorKind);

        // Cross-tenant isolation: User A in Tenant B cannot mark Tenant A's notification read
        await using var tenantBDb = CreateTenantDbContext(tenantB, userA, Guid.NewGuid(), TenantMembershipRole.Owner);
        var tenantBService = new NotificationInboxService(
            new StubEvaluator(tenantB, userA, Guid.NewGuid(), TenantMembershipRole.Owner),
            tenantBDb,
            TimeProvider.System);

        var crossTenantMark = await tenantBService.MarkReadAsync(userANotifId);
        Assert.False(crossTenantMark.IsSuccess);
        Assert.Equal(NotificationOperationErrorKind.NotFound, crossTenantMark.ErrorKind);

        // Mark one read
        var markOne = await userAService.MarkReadAsync(userANotifId);
        Assert.True(markOne.IsSuccess);
        Assert.True(markOne.Data!.IsRead);
        Assert.NotNull(markOne.Data.ReadAtUtc);

        var unreadAfterOne = await userAService.GetUnreadCountAsync();
        Assert.True(unreadAfterOne.IsSuccess);
        Assert.Equal(1, unreadAfterOne.Data!.UnreadCount);

        var unreadList = await userAService.ListAsync(unreadOnly: true);
        Assert.True(unreadList.IsSuccess);
        Assert.Single(unreadList.Data!.Items);

        // Mark all read
        var markAll = await userAService.MarkAllReadAsync();
        Assert.True(markAll.IsSuccess);
        Assert.Equal(1, markAll.Data!.MarkedCount);

        var unreadAfterAll = await userAService.GetUnreadCountAsync();
        Assert.Equal(0, unreadAfterAll.Data!.UnreadCount);
    }

    [Fact]
    public async Task PreferencesAndDeadLetterRequeueRbacWork()
    {
        var tenantId = Guid.NewGuid();
        var memberId = Guid.NewGuid();
        var adminId = Guid.NewGuid();
        var now = DateTime.UtcNow;

        var deadOutbox = NotificationOutboxEvent.Create(
            tenantId, NotificationEventTypes.WorkOrderAssigned, 1,
            $"dead-{Guid.NewGuid():N}", null, "WorkOrder", Guid.NewGuid(), "{}", null, now, 1);
        deadOutbox.RecordFailure("SMTP_DOWN", now, now.AddMinutes(1));
        Assert.Equal(NotificationOutboxStatus.DeadLettered, deadOutbox.Status);

        var activeOutbox = NotificationOutboxEvent.Create(
            tenantId, NotificationEventTypes.WorkOrderStarted, 1,
            $"pending-{Guid.NewGuid():N}", null, "WorkOrder", Guid.NewGuid(), "{}", null, now, 3);

        await using (var db = CreateDbContext())
        using (db.CreatePrivilegedTenantBypassScope("Seed notifications API preferences test"))
        {
            db.NotificationOutboxEvents.AddRange(deadOutbox, activeOutbox);
            await db.SaveChangesAsync();
        }

        await using var memberDb = CreateTenantDbContext(tenantId, memberId, Guid.NewGuid(), TenantMembershipRole.Member);
        var memberService = new NotificationInboxService(
            new StubEvaluator(tenantId, memberId, Guid.NewGuid(), TenantMembershipRole.Member),
            memberDb,
            TimeProvider.System);

        var prefs = await memberService.GetPreferencesAsync();
        Assert.True(prefs.IsSuccess);
        Assert.Equal(NotificationEventTypes.All.Count * 2, prefs.Data!.Items.Count);
        Assert.All(prefs.Data.Items, p => Assert.True(p.IsEnabled));

        var invalidPref = await memberService.UpdatePreferenceAsync(
            new UpdateNotificationPreferenceRequest("UnknownEvent", NotificationChannel.Email, false));
        Assert.False(invalidPref.IsSuccess);
        Assert.Equal(NotificationOperationErrorKind.Validation, invalidPref.ErrorKind);

        var updatedPref = await memberService.UpdatePreferenceAsync(
            new UpdateNotificationPreferenceRequest(NotificationEventTypes.WorkOrderAssigned, NotificationChannel.Email, false));
        Assert.True(updatedPref.IsSuccess);
        Assert.False(updatedPref.Data!.IsEnabled);

        var prefsAfter = await memberService.GetPreferencesAsync();
        var emailAssigned = prefsAfter.Data!.Items.Single(
            p => p.EventType == NotificationEventTypes.WorkOrderAssigned && p.Channel == NotificationChannel.Email);
        Assert.False(emailAssigned.IsEnabled);

        // Member cannot requeue dead-lettered outbox event
        var memberRequeue = await memberService.RequeueDeadLetterAsync(deadOutbox.Id);
        Assert.False(memberRequeue.IsSuccess);

        // Admin can requeue dead-lettered outbox event
        await using var adminDb = CreateTenantDbContext(tenantId, adminId, Guid.NewGuid(), TenantMembershipRole.Administrator);
        var adminService = new NotificationInboxService(
            new StubEvaluator(tenantId, adminId, Guid.NewGuid(), TenantMembershipRole.Administrator),
            adminDb,
            TimeProvider.System);

        var adminRequeue = await adminService.RequeueDeadLetterAsync(deadOutbox.Id);
        Assert.True(adminRequeue.IsSuccess);
        Assert.Equal(NotificationOutboxStatus.Pending, adminRequeue.Data!.Status);
        Assert.Equal(0, adminRequeue.Data.AttemptCount);

        var conflictRequeue = await adminService.RequeueDeadLetterAsync(activeOutbox.Id);
        Assert.False(conflictRequeue.IsSuccess);
        Assert.Equal(NotificationOperationErrorKind.Conflict, conflictRequeue.ErrorKind);
    }
}

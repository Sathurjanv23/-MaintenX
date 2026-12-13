namespace MaintenX.Api.Application.Notifications.Services;

using System.Data;
using MaintenX.Api.Domain.Notifications;
using MaintenX.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

public sealed record NotificationDispatchCycleResult(
    int ClaimedCount,
    int DispatchedCount,
    int FailedCount,
    int DeadLetteredCount);

public interface INotificationOutboxDispatcher
{
    Task<NotificationDispatchCycleResult> PollAndDispatchOnceAsync(CancellationToken ct = default);
}

public sealed class NotificationOutboxDispatcher : INotificationOutboxDispatcher
{
    private const int DefaultBatchSize = 20;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly INotificationRecipientResolver _recipientResolver;
    private readonly INotificationEmailSender _emailSender;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<NotificationOutboxDispatcher> _logger;
    private readonly string _workerId = $"{Environment.MachineName}-{Guid.NewGuid():N}"[..32];

    public NotificationOutboxDispatcher(
        IServiceScopeFactory scopeFactory,
        INotificationRecipientResolver recipientResolver,
        INotificationEmailSender emailSender,
        TimeProvider timeProvider,
        ILogger<NotificationOutboxDispatcher> logger)
    {
        _scopeFactory = scopeFactory ?? throw new ArgumentNullException(nameof(scopeFactory));
        _recipientResolver = recipientResolver ?? throw new ArgumentNullException(nameof(recipientResolver));
        _emailSender = emailSender ?? throw new ArgumentNullException(nameof(emailSender));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public async Task<NotificationDispatchCycleResult> PollAndDispatchOnceAsync(CancellationToken ct = default)
    {
        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var claimed = await ClaimDueEventsAsync(now, ct);
        if (claimed.Count == 0)
        {
            return new NotificationDispatchCycleResult(0, 0, 0, 0);
        }

        int dispatched = 0;
        int failed = 0;
        int deadLettered = 0;

        foreach (var evt in claimed)
        {
            if (ct.IsCancellationRequested) break;
            var (ok, dead) = await DispatchSingleEventAsync(evt, ct);
            if (ok) dispatched++;
            else
            {
                failed++;
                if (dead) deadLettered++;
            }
        }

        return new NotificationDispatchCycleResult(claimed.Count, dispatched, failed, deadLettered);
    }

    private async Task<List<NotificationOutboxEvent>> ClaimDueEventsAsync(DateTime nowUtc, CancellationToken ct)
    {
        using var scope = _scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<MaintenXDbContext>();
        using var bypass = db.CreatePrivilegedTenantBypassScope("Notification worker batch claim");

        var strategy = db.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(async () =>
        {
            await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
            var pendingStatus = nameof(NotificationOutboxStatus.Pending);
            var claimedStatus = nameof(NotificationOutboxStatus.Claimed);

            var candidates = await db.NotificationOutboxEvents
                .FromSqlInterpolated($"""
                    SELECT *
                    FROM platform.notification_outbox_events
                    WHERE (status = {pendingStatus} AND next_attempt_at_utc <= {nowUtc})
                       OR (status = {claimedStatus} AND lease_expires_at_utc IS NOT NULL AND lease_expires_at_utc <= {nowUtc})
                    ORDER BY next_attempt_at_utc ASC
                    LIMIT {DefaultBatchSize}
                    FOR UPDATE SKIP LOCKED
                    """)
                .IgnoreQueryFilters()
                .ToListAsync(ct);

            var leaseUntil = nowUtc.AddMinutes(2);
            foreach (var evt in candidates)
            {
                evt.Claim(_workerId, leaseUntil);
            }

            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return candidates;
        });
    }

    private async Task<(bool Dispatched, bool DeadLettered)> DispatchSingleEventAsync(
        NotificationOutboxEvent evt,
        CancellationToken ct)
    {
        var now = _timeProvider.GetUtcNow().UtcDateTime;
        IReadOnlyList<ResolvedNotificationRecipient> recipients;
        HashSet<string> alreadySentKeys;

        using (var readScope = _scopeFactory.CreateScope())
        {
            var db = readScope.ServiceProvider.GetRequiredService<MaintenXDbContext>();
            using var bypass = db.CreatePrivilegedTenantBypassScope("Notification recipient resolution");
            recipients = await _recipientResolver.ResolveAsync(db, evt, ct);
            alreadySentKeys = (await db.NotificationDeliveryAttempts.AsNoTracking()
                .Where(a => a.TenantId == evt.TenantId && a.OutboxEventId == evt.Id && a.Status == NotificationDeliveryStatus.Sent)
                .Select(a => a.DeduplicationKey)
                .ToListAsync(ct)).ToHashSet(StringComparer.Ordinal);
        }

        var message = NotificationMessageFormatter.Format(evt);
        var pendingNotifications = new List<TenantNotification>();
        var newAttempts = new List<NotificationDeliveryAttempt>();
        string? transientFailure = null;

        // Perform external email sends OUTSIDE any database transaction.
        foreach (var recipient in recipients)
        {
            if (recipient.AllowInApp)
            {
                var inAppKey = $"InApp:{evt.Id:N}:{recipient.UserId:N}";
                if (!alreadySentKeys.Contains(inAppKey))
                {
                    pendingNotifications.Add(TenantNotification.Create(
                        evt.TenantId,
                        recipient.UserId,
                        evt.SiteId,
                        evt.Id,
                        evt.EventType,
                        message.Severity,
                        message.Title,
                        message.Body,
                        evt.ResourceType,
                        evt.ResourceId,
                        now));
                    newAttempts.Add(NotificationDeliveryAttempt.Record(
                        evt.TenantId, evt.Id, recipient.UserId, NotificationChannel.InApp,
                        inAppKey, NotificationDeliveryStatus.Sent, null, null, null, now));
                }
            }

            if (recipient.AllowEmail && !string.IsNullOrWhiteSpace(recipient.Email))
            {
                var emailKey = $"Email:{evt.Id:N}:{recipient.UserId:N}";
                if (!alreadySentKeys.Contains(emailKey))
                {
                    var (ok, msgId, errCode, errMsg, transient) = await _emailSender.SendAsync(
                        recipient.Email, message.Title, message.Body, message.HtmlBody, ct);

                    if (ok)
                    {
                        newAttempts.Add(NotificationDeliveryAttempt.Record(
                            evt.TenantId, evt.Id, recipient.UserId, NotificationChannel.Email,
                            emailKey, NotificationDeliveryStatus.Sent, msgId, null, null, now));
                    }
                    else if (transient)
                    {
                        transientFailure ??= errMsg ?? "Transient email delivery failure.";
                        newAttempts.Add(NotificationDeliveryAttempt.Record(
                            evt.TenantId, evt.Id, recipient.UserId, NotificationChannel.Email,
                            $"{emailKey}:attempt:{evt.AttemptCount + 1}", NotificationDeliveryStatus.Failed, null, errCode, errMsg, now));
                    }
                    else
                    {
                        // Permanent/unconfigured email does not block InApp delivery.
                        newAttempts.Add(NotificationDeliveryAttempt.Record(
                            evt.TenantId, evt.Id, recipient.UserId, NotificationChannel.Email,
                            emailKey, NotificationDeliveryStatus.Skipped, null, errCode, errMsg, now));
                    }
                }
            }
        }

        using var writeScope = _scopeFactory.CreateScope();
        var writeDb = writeScope.ServiceProvider.GetRequiredService<MaintenXDbContext>();
        using var writeBypass = writeDb.CreatePrivilegedTenantBypassScope("Notification dispatch persistence");

        var strategy = writeDb.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(async () =>
        {
            await using var tx = await writeDb.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
            var tracked = await writeDb.NotificationOutboxEvents
                .FirstOrDefaultAsync(e => e.TenantId == evt.TenantId && e.Id == evt.Id, ct);
            if (tracked is null) return (false, false);

            if (pendingNotifications.Count > 0) writeDb.TenantNotifications.AddRange(pendingNotifications);
            if (newAttempts.Count > 0) writeDb.NotificationDeliveryAttempts.AddRange(newAttempts);

            if (transientFailure is null)
            {
                tracked.MarkDispatched(now);
                await writeDb.SaveChangesAsync(ct);
                await tx.CommitAsync(ct);
                return (true, false);
            }

            var backoffSeconds = 5 * (1 << Math.Min(tracked.AttemptCount, 6));
            tracked.RecordFailure(transientFailure, now, now.AddSeconds(backoffSeconds));
            await writeDb.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            _logger.LogWarning("Notification outbox event {EventId} failed attempt {Attempt}/{Max}: {Error}",
                tracked.Id, tracked.AttemptCount, tracked.MaxAttempts, transientFailure);
            return (false, tracked.Status == NotificationOutboxStatus.DeadLettered);
        });
    }
}

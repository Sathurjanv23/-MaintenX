namespace MaintenX.UnitTests.Notifications;

using MaintenX.Api.Domain.Notifications;
using Xunit;

public sealed class NotificationDomainTests
{
    [Fact]
    public void OutboxEvent_TransitionsFromClaimToDeadLetterAndRequeue()
    {
        var now = new DateTime(2026, 12, 10, 18, 0, 0, DateTimeKind.Utc);
        var evt = NotificationOutboxEvent.Create(
            Guid.NewGuid(),
            "WorkOrderAssigned",
            1,
            "wo-1-assigned-v2",
            Guid.NewGuid(),
            "WorkOrder",
            Guid.NewGuid(),
            "{\"referenceNumber\":\"WO-000001\"}",
            "corr-1",
            now,
            maxAttempts: 2);

        Assert.Equal(NotificationOutboxStatus.Pending, evt.Status);

        evt.Claim("worker-1", now.AddMinutes(2));
        Assert.Equal(NotificationOutboxStatus.Claimed, evt.Status);
        Assert.Equal("worker-1", evt.ClaimedByWorkerId);

        evt.RecordFailure("SMTP timeout", now.AddSeconds(5), now.AddSeconds(35));
        Assert.Equal(NotificationOutboxStatus.Pending, evt.Status);
        Assert.Equal(1, evt.AttemptCount);

        evt.RecordFailure("SMTP rejected", now.AddSeconds(40), now.AddSeconds(100));
        Assert.Equal(NotificationOutboxStatus.DeadLettered, evt.Status);
        Assert.Equal(2, evt.AttemptCount);

        evt.RequeueFromDeadLetter(now.AddMinutes(5));
        Assert.Equal(NotificationOutboxStatus.Pending, evt.Status);
        Assert.Equal(0, evt.AttemptCount);
        Assert.Null(evt.LastError);
    }

    [Fact]
    public void TenantNotification_MarkReadIsIdempotent()
    {
        var now = new DateTime(2026, 12, 10, 18, 0, 0, DateTimeKind.Utc);
        var notif = TenantNotification.Create(
            Guid.NewGuid(),
            Guid.NewGuid(),
            null,
            Guid.NewGuid(),
            "WorkOrderAssigned",
            "Info",
            "Assigned WO-000001",
            "Pump repair assigned to you.",
            "WorkOrder",
            Guid.NewGuid(),
            now);

        Assert.False(notif.IsRead);
        notif.MarkRead(now.AddMinutes(1));
        Assert.True(notif.IsRead);
        var firstRead = notif.ReadAtUtc;

        notif.MarkRead(now.AddMinutes(5));
        Assert.Equal(firstRead, notif.ReadAtUtc);
    }
}

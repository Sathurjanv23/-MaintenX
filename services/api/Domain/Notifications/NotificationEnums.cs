namespace MaintenX.Api.Domain.Notifications;

public enum NotificationOutboxStatus
{
    Pending = 1,
    Claimed = 2,
    Dispatched = 3,
    DeadLettered = 4
}

public enum NotificationChannel
{
    InApp = 1,
    Email = 2
}

public enum NotificationDeliveryStatus
{
    Sent = 1,
    Failed = 2,
    Skipped = 3
}

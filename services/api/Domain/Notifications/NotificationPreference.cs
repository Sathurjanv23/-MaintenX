namespace MaintenX.Api.Domain.Notifications;

using MaintenX.Api.Domain.Tenants;

public sealed class NotificationPreference : ITenantEntity
{
    private NotificationPreference()
    {
    }

    public Guid Id { get; private set; }
    public Guid TenantId { get; private set; }
    public Guid UserId { get; private set; }
    public NotificationChannel Channel { get; private set; }
    public string EventType { get; private set; } = string.Empty;
    public bool IsEnabled { get; private set; }
    public DateTime UpdatedAtUtc { get; private set; }

    public static NotificationPreference Create(
        Guid tenantId,
        Guid userId,
        NotificationChannel channel,
        string eventType,
        bool isEnabled,
        DateTime utcNow)
    {
        if (tenantId == Guid.Empty) throw new ArgumentException("TenantId is required.", nameof(tenantId));
        if (userId == Guid.Empty) throw new ArgumentException("UserId is required.", nameof(userId));
        if (string.IsNullOrWhiteSpace(eventType)) throw new ArgumentException("EventType is required.", nameof(eventType));

        return new NotificationPreference
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            UserId = userId,
            Channel = channel,
            EventType = eventType.Trim(),
            IsEnabled = isEnabled,
            UpdatedAtUtc = utcNow
        };
    }

    public void SetEnabled(bool isEnabled, DateTime utcNow)
    {
        IsEnabled = isEnabled;
        UpdatedAtUtc = utcNow;
    }
}

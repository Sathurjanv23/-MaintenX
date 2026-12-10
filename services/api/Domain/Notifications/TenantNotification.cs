namespace MaintenX.Api.Domain.Notifications;

using MaintenX.Api.Domain.Tenants;

public sealed class TenantNotification : ITenantEntity
{
    private TenantNotification()
    {
    }

    public Guid Id { get; private set; }
    public Guid TenantId { get; private set; }
    public Guid RecipientUserId { get; private set; }
    public Guid? SiteId { get; private set; }
    public Guid OutboxEventId { get; private set; }
    public string EventType { get; private set; } = string.Empty;
    public string Severity { get; private set; } = "Info";
    public string Title { get; private set; } = string.Empty;
    public string Message { get; private set; } = string.Empty;
    public string ResourceType { get; private set; } = string.Empty;
    public Guid ResourceId { get; private set; }
    public bool IsRead { get; private set; }
    public DateTime? ReadAtUtc { get; private set; }
    public DateTime CreatedAtUtc { get; private set; }

    public static TenantNotification Create(
        Guid tenantId,
        Guid recipientUserId,
        Guid? siteId,
        Guid outboxEventId,
        string eventType,
        string severity,
        string title,
        string message,
        string resourceType,
        Guid resourceId,
        DateTime utcNow)
    {
        if (tenantId == Guid.Empty) throw new ArgumentException("TenantId is required.", nameof(tenantId));
        if (recipientUserId == Guid.Empty) throw new ArgumentException("RecipientUserId is required.", nameof(recipientUserId));
        if (outboxEventId == Guid.Empty) throw new ArgumentException("OutboxEventId is required.", nameof(outboxEventId));
        if (string.IsNullOrWhiteSpace(title)) throw new ArgumentException("Title is required.", nameof(title));

        return new TenantNotification
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            RecipientUserId = recipientUserId,
            SiteId = siteId,
            OutboxEventId = outboxEventId,
            EventType = eventType.Trim(),
            Severity = string.IsNullOrWhiteSpace(severity) ? "Info" : severity.Trim(),
            Title = title.Trim().Length > 200 ? title.Trim()[..200] : title.Trim(),
            Message = (message ?? string.Empty).Trim().Length > 1000 ? (message ?? string.Empty).Trim()[..1000] : (message ?? string.Empty).Trim(),
            ResourceType = resourceType.Trim(),
            ResourceId = resourceId,
            IsRead = false,
            CreatedAtUtc = utcNow
        };
    }

    public void MarkRead(DateTime utcNow)
    {
        if (IsRead) return;
        IsRead = true;
        ReadAtUtc = utcNow;
    }
}

namespace MaintenX.Api.Domain.Notifications;

using MaintenX.Api.Domain.Tenants;

public sealed class NotificationOutboxEvent : ITenantEntity
{
    private NotificationOutboxEvent()
    {
    }

    public Guid Id { get; private set; }
    public Guid TenantId { get; private set; }
    public string EventType { get; private set; } = string.Empty;
    public int EventVersion { get; private set; }
    public string OccurrenceKey { get; private set; } = string.Empty;
    public Guid? SiteId { get; private set; }
    public string ResourceType { get; private set; } = string.Empty;
    public Guid ResourceId { get; private set; }
    public string PayloadJson { get; private set; } = "{}";
    public string? CorrelationId { get; private set; }
    public NotificationOutboxStatus Status { get; private set; }
    public int AttemptCount { get; private set; }
    public int MaxAttempts { get; private set; }
    public string? ClaimedByWorkerId { get; private set; }
    public DateTime? LeaseExpiresAtUtc { get; private set; }
    public DateTime NextAttemptAtUtc { get; private set; }
    public string? LastError { get; private set; }
    public DateTime CreatedAtUtc { get; private set; }
    public DateTime? ProcessedAtUtc { get; private set; }

    public static NotificationOutboxEvent Create(
        Guid tenantId,
        string eventType,
        int eventVersion,
        string occurrenceKey,
        Guid? siteId,
        string resourceType,
        Guid resourceId,
        string payloadJson,
        string? correlationId,
        DateTime utcNow,
        int maxAttempts = 5)
    {
        if (tenantId == Guid.Empty) throw new ArgumentException("TenantId is required.", nameof(tenantId));
        if (string.IsNullOrWhiteSpace(eventType)) throw new ArgumentException("EventType is required.", nameof(eventType));
        if (string.IsNullOrWhiteSpace(occurrenceKey)) throw new ArgumentException("OccurrenceKey is required.", nameof(occurrenceKey));
        if (string.IsNullOrWhiteSpace(resourceType)) throw new ArgumentException("ResourceType is required.", nameof(resourceType));
        if (resourceId == Guid.Empty) throw new ArgumentException("ResourceId is required.", nameof(resourceId));
        if (eventVersion < 1) throw new ArgumentException("EventVersion must be >= 1.", nameof(eventVersion));
        if (maxAttempts < 1) throw new ArgumentException("MaxAttempts must be >= 1.", nameof(maxAttempts));

        var trimmedType = eventType.Trim();
        var trimmedKey = occurrenceKey.Trim();
        var trimmedResType = resourceType.Trim();
        var trimmedPayload = string.IsNullOrWhiteSpace(payloadJson) ? "{}" : payloadJson;
        if (trimmedPayload.Length > 16000) trimmedPayload = trimmedPayload[..16000];

        return new NotificationOutboxEvent
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            EventType = trimmedType.Length > 128 ? trimmedType[..128] : trimmedType,
            EventVersion = eventVersion,
            OccurrenceKey = trimmedKey.Length > 200 ? trimmedKey[..200] : trimmedKey,
            SiteId = siteId,
            ResourceType = trimmedResType.Length > 64 ? trimmedResType[..64] : trimmedResType,
            ResourceId = resourceId,
            PayloadJson = trimmedPayload,
            CorrelationId = string.IsNullOrWhiteSpace(correlationId) ? null : correlationId.Trim(),
            Status = NotificationOutboxStatus.Pending,
            AttemptCount = 0,
            MaxAttempts = maxAttempts,
            NextAttemptAtUtc = utcNow,
            CreatedAtUtc = utcNow
        };
    }

    public void Claim(string workerId, DateTime leaseExpiresAtUtc)
    {
        if (string.IsNullOrWhiteSpace(workerId)) throw new ArgumentException("WorkerId is required.", nameof(workerId));
        Status = NotificationOutboxStatus.Claimed;
        ClaimedByWorkerId = workerId.Length > 128 ? workerId[..128] : workerId;
        LeaseExpiresAtUtc = leaseExpiresAtUtc;
    }

    public void MarkDispatched(DateTime utcNow)
    {
        Status = NotificationOutboxStatus.Dispatched;
        ClaimedByWorkerId = null;
        LeaseExpiresAtUtc = null;
        LastError = null;
        ProcessedAtUtc = utcNow;
    }

    public void RecordFailure(string error, DateTime utcNow, DateTime nextRetryAtUtc)
    {
        AttemptCount++;
        ClaimedByWorkerId = null;
        LeaseExpiresAtUtc = null;
        LastError = string.IsNullOrWhiteSpace(error)
            ? "Notification dispatch failed."
            : (error.Length > 1000 ? error[..1000] : error);

        if (AttemptCount >= MaxAttempts)
        {
            Status = NotificationOutboxStatus.DeadLettered;
            ProcessedAtUtc = utcNow;
        }
        else
        {
            Status = NotificationOutboxStatus.Pending;
            NextAttemptAtUtc = nextRetryAtUtc;
        }
    }

    public void RequeueFromDeadLetter(DateTime utcNow)
    {
        if (Status != NotificationOutboxStatus.DeadLettered)
            throw new InvalidOperationException("Only dead-lettered events can be requeued.");
        Status = NotificationOutboxStatus.Pending;
        AttemptCount = 0;
        ClaimedByWorkerId = null;
        LeaseExpiresAtUtc = null;
        LastError = null;
        ProcessedAtUtc = null;
        NextAttemptAtUtc = utcNow;
    }
}

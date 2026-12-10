namespace MaintenX.Api.Domain.Notifications;

using MaintenX.Api.Domain.Tenants;

public sealed class NotificationDeliveryAttempt : ITenantEntity
{
    private NotificationDeliveryAttempt()
    {
    }

    public Guid Id { get; private set; }
    public Guid TenantId { get; private set; }
    public Guid OutboxEventId { get; private set; }
    public Guid RecipientUserId { get; private set; }
    public NotificationChannel Channel { get; private set; }
    public string DeduplicationKey { get; private set; } = string.Empty;
    public NotificationDeliveryStatus Status { get; private set; }
    public string? ProviderMessageId { get; private set; }
    public string? ErrorCode { get; private set; }
    public string? ErrorMessage { get; private set; }
    public DateTime AttemptedAtUtc { get; private set; }

    public static NotificationDeliveryAttempt Record(
        Guid tenantId,
        Guid outboxEventId,
        Guid recipientUserId,
        NotificationChannel channel,
        string deduplicationKey,
        NotificationDeliveryStatus status,
        string? providerMessageId,
        string? errorCode,
        string? errorMessage,
        DateTime utcNow)
    {
        if (tenantId == Guid.Empty) throw new ArgumentException("TenantId is required.", nameof(tenantId));
        if (outboxEventId == Guid.Empty) throw new ArgumentException("OutboxEventId is required.", nameof(outboxEventId));
        if (recipientUserId == Guid.Empty) throw new ArgumentException("RecipientUserId is required.", nameof(recipientUserId));
        if (string.IsNullOrWhiteSpace(deduplicationKey)) throw new ArgumentException("DeduplicationKey is required.", nameof(deduplicationKey));

        return new NotificationDeliveryAttempt
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            OutboxEventId = outboxEventId,
            RecipientUserId = recipientUserId,
            Channel = channel,
            DeduplicationKey = deduplicationKey.Trim().Length > 256 ? deduplicationKey.Trim()[..256] : deduplicationKey.Trim(),
            Status = status,
            ProviderMessageId = string.IsNullOrWhiteSpace(providerMessageId) ? null : providerMessageId.Trim(),
            ErrorCode = string.IsNullOrWhiteSpace(errorCode) ? null : errorCode.Trim(),
            ErrorMessage = string.IsNullOrWhiteSpace(errorMessage) ? null : (errorMessage.Length > 500 ? errorMessage[..500] : errorMessage),
            AttemptedAtUtc = utcNow
        };
    }
}

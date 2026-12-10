namespace MaintenX.Api.Application.Notifications.Services;

using System.Text.Json;
using MaintenX.Api.Domain.Notifications;
using MaintenX.Api.Infrastructure.Persistence;

public interface INotificationOutboxWriter
{
    void EnqueueWorkOrderEvent(
        Guid tenantId,
        string eventType,
        string occurrenceKey,
        Guid? siteId,
        Guid workOrderId,
        string referenceNumber,
        string title,
        string priority,
        string status,
        Guid? assignedToUserId,
        Guid actorUserId,
        string? correlationId,
        DateTime utcNow);
}

public sealed class NotificationOutboxWriter : INotificationOutboxWriter
{
    private readonly MaintenXDbContext _dbContext;

    public NotificationOutboxWriter(MaintenXDbContext dbContext)
    {
        _dbContext = dbContext ?? throw new ArgumentNullException(nameof(dbContext));
    }

    public void EnqueueWorkOrderEvent(
        Guid tenantId,
        string eventType,
        string occurrenceKey,
        Guid? siteId,
        Guid workOrderId,
        string referenceNumber,
        string title,
        string priority,
        string status,
        Guid? assignedToUserId,
        Guid actorUserId,
        string? correlationId,
        DateTime utcNow)
    {
        // Only non-sensitive metadata is persisted in the outbox payload (no private notes, photos, or tokens).
        var payloadJson = JsonSerializer.Serialize(new
        {
            referenceNumber,
            title,
            priority,
            status,
            siteId,
            assignedToUserId,
            actorUserId
        });

        var evt = NotificationOutboxEvent.Create(
            tenantId,
            eventType,
            1,
            occurrenceKey,
            siteId,
            "WorkOrder",
            workOrderId,
            payloadJson,
            correlationId,
            utcNow);

        _dbContext.NotificationOutboxEvents.Add(evt);
    }
}

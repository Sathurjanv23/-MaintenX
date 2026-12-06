namespace MaintenX.Api.Domain.WorkOrders;

using MaintenX.Api.Domain.Assets;
using MaintenX.Api.Domain.Facilities;
using MaintenX.Api.Domain.Tenants;

public enum WorkOrderAction
{
    Created = 1,
    MetadataUpdated = 2,
    Triaged = 3,
    Assigned = 4,
    Reassigned = 5,
    Started = 6,
    Held = 7,
    Resumed = 8,
    ResolutionSubmitted = 9,
    VerifiedAndClosed = 10,
    Reopened = 11,
    Cancelled = 12
}

/// <summary>
/// Append-only durable history record for work order lifecycle and assignment changes.
/// </summary>
public sealed class WorkOrderHistory : ITenantEntity
{
    public const int MaxReasonLength = 500;
    public const int MaxCorrelationIdLength = 128;

    public Guid Id { get; private set; }
    public Guid TenantId { get; private set; }
    public Guid WorkOrderId { get; private set; }
    public Guid ActorUserId { get; private set; }
    public WorkOrderAction Action { get; private set; }
    public WorkOrderStatus? PreviousStatus { get; private set; }
    public WorkOrderStatus ResultingStatus { get; private set; }
    public Guid? PreviousAssigneeUserId { get; private set; }
    public Guid? ResultingAssigneeUserId { get; private set; }
    public string? Reason { get; private set; }
    public DateTime OccurredAtUtc { get; private set; }
    public long ResultingVersion { get; private set; }
    public string? CorrelationId { get; private set; }

    public WorkOrderHistory()
    {
    }

    public static WorkOrderHistory Record(
        Guid tenantId,
        Guid workOrderId,
        Guid actorUserId,
        WorkOrderAction action,
        WorkOrderStatus? previousStatus,
        WorkOrderStatus resultingStatus,
        Guid? previousAssigneeUserId,
        Guid? resultingAssigneeUserId,
        string? reason,
        DateTime occurredAtUtc,
        long resultingVersion,
        string? correlationId)
    {
        if (tenantId == Guid.Empty) throw new ArgumentException("TenantId must not be empty.", nameof(tenantId));
        if (workOrderId == Guid.Empty) throw new ArgumentException("WorkOrderId must not be empty.", nameof(workOrderId));
        if (actorUserId == Guid.Empty) throw new ArgumentException("ActorUserId must not be empty.", nameof(actorUserId));
        if (resultingVersion < 1) throw new ArgumentException("ResultingVersion must be >= 1.", nameof(resultingVersion));

        return new WorkOrderHistory
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            WorkOrderId = workOrderId,
            ActorUserId = actorUserId,
            Action = action,
            PreviousStatus = previousStatus,
            ResultingStatus = resultingStatus,
            PreviousAssigneeUserId = previousAssigneeUserId,
            ResultingAssigneeUserId = resultingAssigneeUserId,
            Reason = Site.ValidateOptionalText(reason, MaxReasonLength, nameof(reason)),
            OccurredAtUtc = Asset.EnsureUtc(occurredAtUtc),
            ResultingVersion = resultingVersion,
            CorrelationId = Site.ValidateOptionalText(correlationId, MaxCorrelationIdLength, nameof(correlationId))
        };
    }
}

namespace MaintenX.Api.Domain.WorkOrders;

using MaintenX.Api.Domain.Tenants;

/// <summary>
/// Durable per-item execution state for a work order's immutable checklist snapshot.
/// </summary>
public sealed class WorkOrderChecklistExecution : ITenantEntity
{
    private WorkOrderChecklistExecution()
    {
    }

    public Guid Id { get; private set; }
    public Guid TenantId { get; private set; }
    public Guid WorkOrderId { get; private set; }
    public string ChecklistItemKey { get; private set; } = string.Empty;
    public long SnapshotVersion { get; private set; }
    public bool IsRequiredSnapshot { get; private set; }
    public bool IsCompleted { get; private set; }
    public string? ResponseValue { get; private set; }
    public Guid? CompletedByUserId { get; private set; }
    public DateTime? CompletedAtUtc { get; private set; }
    public DateTime CreatedAtUtc { get; private set; }
    public DateTime UpdatedAtUtc { get; private set; }
    public long Version { get; private set; }

    public static WorkOrderChecklistExecution Create(
        Guid tenantId,
        Guid workOrderId,
        string checklistItemKey,
        long snapshotVersion,
        bool isRequiredSnapshot,
        bool isCompleted,
        string? responseValue,
        Guid actorUserId,
        DateTime utcNow)
    {
        if (tenantId == Guid.Empty) throw new ArgumentException("TenantId is required.", nameof(tenantId));
        if (workOrderId == Guid.Empty) throw new ArgumentException("WorkOrderId is required.", nameof(workOrderId));
        if (string.IsNullOrWhiteSpace(checklistItemKey)) throw new ArgumentException("ChecklistItemKey is required.", nameof(checklistItemKey));
        if (actorUserId == Guid.Empty) throw new ArgumentException("ActorUserId is required.", nameof(actorUserId));

        var normalizedKey = checklistItemKey.Trim();
        if (normalizedKey.Length > 64) throw new ArgumentException("ChecklistItemKey cannot exceed 64 characters.", nameof(checklistItemKey));

        var normalizedResponse = NormalizeResponse(responseValue);

        return new WorkOrderChecklistExecution
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            WorkOrderId = workOrderId,
            ChecklistItemKey = normalizedKey,
            SnapshotVersion = snapshotVersion,
            IsRequiredSnapshot = isRequiredSnapshot,
            IsCompleted = isCompleted,
            ResponseValue = normalizedResponse,
            CompletedByUserId = isCompleted ? actorUserId : null,
            CompletedAtUtc = isCompleted ? utcNow : null,
            CreatedAtUtc = utcNow,
            UpdatedAtUtc = utcNow,
            Version = 1
        };
    }

    public void UpdateExecution(
        bool isCompleted,
        string? responseValue,
        Guid actorUserId,
        DateTime utcNow)
    {
        if (actorUserId == Guid.Empty) throw new ArgumentException("ActorUserId is required.", nameof(actorUserId));

        IsCompleted = isCompleted;
        ResponseValue = NormalizeResponse(responseValue);
        CompletedByUserId = isCompleted ? actorUserId : null;
        CompletedAtUtc = isCompleted ? utcNow : null;
        UpdatedAtUtc = utcNow;
        Version++;
    }

    private static string? NormalizeResponse(string? responseValue)
    {
        if (string.IsNullOrWhiteSpace(responseValue)) return null;
        var trimmed = responseValue.Trim();
        if (trimmed.Length > 2000)
            throw new ArgumentException("Checklist response value cannot exceed 2000 characters.", nameof(responseValue));
        return trimmed;
    }
}

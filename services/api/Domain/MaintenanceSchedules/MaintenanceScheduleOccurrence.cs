namespace MaintenX.Api.Domain.MaintenanceSchedules;

using MaintenX.Api.Domain.Assets;
using MaintenX.Api.Domain.Tenants;

/// <summary>
/// Durable idempotency record for a single scheduled preventive maintenance occurrence.
/// Unique per (TenantId, ScheduleId, OccurrenceKey).
/// </summary>
public sealed class MaintenanceScheduleOccurrence : ITenantEntity
{
    public const int MaxOccurrenceKeyLength = 128;
    public const int MaxReasonLength = 500;

    public Guid Id { get; private set; }
    public Guid TenantId { get; private set; }
    public Guid ScheduleId { get; private set; }
    public string OccurrenceKey { get; private set; } = string.Empty;
    public long SequenceNumber { get; private set; }
    public DateTime ScheduledDueAtUtc { get; private set; }
    public decimal? TriggerMeterValue { get; private set; }
    public MaintenanceOccurrenceStatus Status { get; private set; } = MaintenanceOccurrenceStatus.Pending;
    public Guid? GeneratedWorkOrderId { get; private set; }
    public string? FailureReason { get; private set; }
    public DateTime CreatedAtUtc { get; private set; }
    public DateTime? ProcessedAtUtc { get; private set; }

    public MaintenanceScheduleOccurrence()
    {
    }

    public static MaintenanceScheduleOccurrence CreatePending(
        Guid tenantId,
        Guid scheduleId,
        string occurrenceKey,
        long sequenceNumber,
        DateTime scheduledDueAtUtc,
        decimal? triggerMeterValue,
        DateTime utcNow)
    {
        if (tenantId == Guid.Empty) throw new ArgumentException("TenantId is required.", nameof(tenantId));
        if (scheduleId == Guid.Empty) throw new ArgumentException("ScheduleId is required.", nameof(scheduleId));
        if (sequenceNumber < 1) throw new ArgumentOutOfRangeException(nameof(sequenceNumber), "SequenceNumber must be at least 1.");

        return new MaintenanceScheduleOccurrence
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            ScheduleId = scheduleId,
            OccurrenceKey = MaintenanceDomainHelpers.NormalizeRequiredText(occurrenceKey, MaxOccurrenceKeyLength, nameof(occurrenceKey)),
            SequenceNumber = sequenceNumber,
            ScheduledDueAtUtc = MaintenanceDomainHelpers.EnsureUtc(scheduledDueAtUtc, nameof(scheduledDueAtUtc)),
            TriggerMeterValue = triggerMeterValue,
            Status = MaintenanceOccurrenceStatus.Pending,
            CreatedAtUtc = MaintenanceDomainHelpers.EnsureUtc(utcNow, nameof(utcNow))
        };
    }

    public void MarkGenerated(Guid workOrderId, DateTime processedAtUtc)
    {
        if (workOrderId == Guid.Empty) throw new ArgumentException("WorkOrderId is required.", nameof(workOrderId));
        if (Status == MaintenanceOccurrenceStatus.Generated)
        {
            if (GeneratedWorkOrderId != workOrderId)
                throw new InvalidOperationException("Occurrence has already generated a different work order.");
            return;
        }

        Status = MaintenanceOccurrenceStatus.Generated;
        GeneratedWorkOrderId = workOrderId;
        FailureReason = null;
        ProcessedAtUtc = MaintenanceDomainHelpers.EnsureUtc(processedAtUtc, nameof(processedAtUtc));
    }

    public void MarkSkipped(string reason, DateTime processedAtUtc)
    {
        Status = MaintenanceOccurrenceStatus.Skipped;
        FailureReason = MaintenanceDomainHelpers.NormalizeOptionalText(reason, MaxReasonLength, nameof(reason));
        ProcessedAtUtc = MaintenanceDomainHelpers.EnsureUtc(processedAtUtc, nameof(processedAtUtc));
    }

    public void MarkFailed(string reason, DateTime processedAtUtc)
    {
        Status = MaintenanceOccurrenceStatus.Failed;
        FailureReason = MaintenanceDomainHelpers.NormalizeRequiredText(reason, MaxReasonLength, nameof(reason));
        ProcessedAtUtc = MaintenanceDomainHelpers.EnsureUtc(processedAtUtc, nameof(processedAtUtc));
    }
}

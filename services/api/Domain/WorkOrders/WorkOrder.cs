namespace MaintenX.Api.Domain.WorkOrders;

using System.Text.RegularExpressions;
using MaintenX.Api.Domain.Assets;
using MaintenX.Api.Domain.Facilities;
using MaintenX.Api.Domain.Tenants;

/// <summary>
/// Tenant-scoped reactive maintenance work order aggregate (FR-012, FR-013, FR-014, FR-016).
/// </summary>
public sealed class WorkOrder : ITenantEntity
{
    public const int MaxReferenceLength = 32;
    public const int MaxTitleLength = 200;
    public const int MaxDescriptionLength = 4000;
    public const int MaxSummaryLength = 2000;
    public const int MaxReasonLength = 500;
    public const int MaxIdempotencyKeyLength = 128;

    private static readonly Regex ReferencePattern = new(
        @"^WO-[0-9]{6,12}$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public Guid Id { get; private set; }
    public Guid TenantId { get; private set; }
    public string ReferenceNumber { get; private set; } = string.Empty;
    public string Title { get; private set; } = string.Empty;
    public string Description { get; private set; } = string.Empty;
    public WorkOrderCategory Category { get; private set; }
    public WorkOrderPriority Priority { get; private set; }
    public WorkOrderStatus Status { get; private set; } = WorkOrderStatus.Open;

    public Guid RequesterUserId { get; private set; }
    public Guid? AssignedToUserId { get; private set; }

    public Guid SiteId { get; private set; }
    public Guid? BuildingId { get; private set; }
    public Guid? FloorId { get; private set; }
    public Guid? FacilityUnitId { get; private set; }
    public Guid? AssetId { get; private set; }

    public string? IdempotencyKey { get; private set; }

    public DateTime ReportedAtUtc { get; private set; }
    public DateTime? TriagedAtUtc { get; private set; }
    public DateTime? AssignedAtUtc { get; private set; }
    public DateTime? ScheduledStartAtUtc { get; private set; }
    public DateTime? ScheduledDueAtUtc { get; private set; }
    public DateTime? ActualStartedAtUtc { get; private set; }
    public DateTime? CompletedAtUtc { get; private set; }
    public DateTime? VerifiedAtUtc { get; private set; }
    public Guid? VerifiedByUserId { get; private set; }
    public DateTime? ClosedAtUtc { get; private set; }
    public DateTime? CancelledAtUtc { get; private set; }

    public string? ResolutionSummary { get; private set; }
    public string? VerificationNotes { get; private set; }
    public string? CancellationReason { get; private set; }
    public string? HoldReason { get; private set; }
    public string? ReopenReason { get; private set; }

    public int LaborMinutes { get; private set; }
    public decimal LaborCost { get; private set; }
    public decimal PartsCost { get; private set; }

    public Guid? MaintenanceScheduleId { get; private set; }
    public Guid? MaintenanceScheduleOccurrenceId { get; private set; }
    public Guid? AssignedTeamId { get; private set; }
    public string? SafetyGuidelines { get; private set; }
    public string? ChecklistSnapshotJson { get; private set; }

    public DateTime CreatedAtUtc { get; private set; }
    public DateTime UpdatedAtUtc { get; private set; }
    public long Version { get; private set; }

    public WorkOrder()
    {
    }

    public void AttachPreventiveMaintenanceContext(
        Guid scheduleId,
        Guid occurrenceId,
        Guid? assignedTeamId,
        string? safetyGuidelines,
        string? checklistSnapshotJson)
    {
        if (scheduleId == Guid.Empty) throw new ArgumentException("ScheduleId is required.", nameof(scheduleId));
        if (occurrenceId == Guid.Empty) throw new ArgumentException("OccurrenceId is required.", nameof(occurrenceId));

        MaintenanceScheduleId = scheduleId;
        MaintenanceScheduleOccurrenceId = occurrenceId;
        AssignedTeamId = assignedTeamId;
        SafetyGuidelines = string.IsNullOrWhiteSpace(safetyGuidelines) ? null : safetyGuidelines.Trim();
        ChecklistSnapshotJson = string.IsNullOrWhiteSpace(checklistSnapshotJson) ? null : checklistSnapshotJson;
    }

    public static string NormalizeAndValidateReference(string referenceNumber, string paramName = "referenceNumber")
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(referenceNumber, paramName);
        var normalized = referenceNumber.Trim().ToUpperInvariant();
        if (normalized.Length > MaxReferenceLength || !ReferencePattern.IsMatch(normalized))
        {
            throw new ArgumentException($"ReferenceNumber '{normalized}' must match WO-NNNNNN.", paramName);
        }

        return normalized;
    }

    public static void ValidateScheduleDates(DateTime? scheduledStartAtUtc, DateTime? scheduledDueAtUtc)
    {
        if (scheduledStartAtUtc.HasValue && scheduledDueAtUtc.HasValue &&
            Asset.EnsureUtc(scheduledDueAtUtc.Value) < Asset.EnsureUtc(scheduledStartAtUtc.Value))
        {
            throw new ArgumentException("ScheduledDueAtUtc cannot be earlier than ScheduledStartAtUtc.", nameof(scheduledDueAtUtc));
        }
    }

    public static void ValidateLaborAndCosts(int laborMinutes, decimal laborCost, decimal partsCost)
    {
        if (laborMinutes < 0) throw new ArgumentException("LaborMinutes cannot be negative.", nameof(laborMinutes));
        if (laborCost < 0m) throw new ArgumentException("LaborCost cannot be negative.", nameof(laborCost));
        if (partsCost < 0m) throw new ArgumentException("PartsCost cannot be negative.", nameof(partsCost));
    }

    public static WorkOrder Create(
        Guid tenantId,
        string referenceNumber,
        string title,
        string description,
        WorkOrderCategory category,
        WorkOrderPriority priority,
        Guid requesterUserId,
        Guid siteId,
        Guid? buildingId,
        Guid? floorId,
        Guid? facilityUnitId,
        Guid? assetId,
        DateTime? scheduledStartAtUtc,
        DateTime? scheduledDueAtUtc,
        string? idempotencyKey,
        DateTime utcNow)
    {
        if (tenantId == Guid.Empty) throw new ArgumentException("TenantId must not be empty.", nameof(tenantId));
        if (requesterUserId == Guid.Empty) throw new ArgumentException("RequesterUserId must not be empty.", nameof(requesterUserId));
        if (!Enum.IsDefined(category)) throw new ArgumentException("Invalid WorkOrderCategory.", nameof(category));
        if (!Enum.IsDefined(priority)) throw new ArgumentException("Invalid WorkOrderPriority.", nameof(priority));
        if (assetId.HasValue && assetId.Value == Guid.Empty) throw new ArgumentException("AssetId must not be empty when specified.", nameof(assetId));

        Asset.ValidateLocationHierarchy(siteId, buildingId, floorId, facilityUnitId);
        ValidateScheduleDates(scheduledStartAtUtc, scheduledDueAtUtc);

        var normalizedRef = NormalizeAndValidateReference(referenceNumber);
        var normalizedTitle = Site.ValidateRequiredText(title, MaxTitleLength, nameof(title));
        var normalizedDesc = Site.ValidateRequiredText(description, MaxDescriptionLength, nameof(description));
        var normalizedKey = Site.ValidateOptionalText(idempotencyKey, MaxIdempotencyKeyLength, nameof(idempotencyKey));
        var timestamp = Asset.EnsureUtc(utcNow);

        return new WorkOrder
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            ReferenceNumber = normalizedRef,
            Title = normalizedTitle,
            Description = normalizedDesc,
            Category = category,
            Priority = priority,
            Status = WorkOrderStatus.Open,
            RequesterUserId = requesterUserId,
            SiteId = siteId,
            BuildingId = buildingId,
            FloorId = floorId,
            FacilityUnitId = facilityUnitId,
            AssetId = assetId,
            IdempotencyKey = normalizedKey,
            ReportedAtUtc = timestamp,
            ScheduledStartAtUtc = scheduledStartAtUtc.HasValue ? Asset.EnsureUtc(scheduledStartAtUtc.Value) : null,
            ScheduledDueAtUtc = scheduledDueAtUtc.HasValue ? Asset.EnsureUtc(scheduledDueAtUtc.Value) : null,
            CreatedAtUtc = timestamp,
            UpdatedAtUtc = timestamp,
            Version = 1
        };
    }

    public bool UpdateMetadata(
        string title,
        string description,
        WorkOrderCategory category,
        DateTime? scheduledStartAtUtc,
        DateTime? scheduledDueAtUtc,
        DateTime utcNow)
    {
        if (Status is WorkOrderStatus.Closed or WorkOrderStatus.Cancelled)
        {
            throw new InvalidOperationException("Closed or cancelled work orders cannot be modified.");
        }

        if (!Enum.IsDefined(category)) throw new ArgumentException("Invalid WorkOrderCategory.", nameof(category));
        ValidateScheduleDates(scheduledStartAtUtc, scheduledDueAtUtc);

        var normalizedTitle = Site.ValidateRequiredText(title, MaxTitleLength, nameof(title));
        var normalizedDesc = Site.ValidateRequiredText(description, MaxDescriptionLength, nameof(description));
        DateTime? normStart = scheduledStartAtUtc.HasValue ? Asset.EnsureUtc(scheduledStartAtUtc.Value) : null;
        DateTime? normDue = scheduledDueAtUtc.HasValue ? Asset.EnsureUtc(scheduledDueAtUtc.Value) : null;

        if (string.Equals(Title, normalizedTitle, StringComparison.Ordinal) &&
            string.Equals(Description, normalizedDesc, StringComparison.Ordinal) &&
            Category == category &&
            ScheduledStartAtUtc == normStart &&
            ScheduledDueAtUtc == normDue)
        {
            return false;
        }

        Title = normalizedTitle;
        Description = normalizedDesc;
        Category = category;
        ScheduledStartAtUtc = normStart;
        ScheduledDueAtUtc = normDue;
        UpdatedAtUtc = Asset.EnsureUtc(utcNow);
        Version++;
        return true;
    }

    public bool Triage(WorkOrderPriority priority, DateTime? scheduledDueAtUtc, DateTime utcNow)
    {
        if (Status is not (WorkOrderStatus.Open or WorkOrderStatus.Reopened or WorkOrderStatus.Triaged))
        {
            throw new InvalidOperationException($"Cannot triage work order in status '{Status}'.");
        }

        if (!Enum.IsDefined(priority)) throw new ArgumentException("Invalid WorkOrderPriority.", nameof(priority));
        DateTime? normDue = scheduledDueAtUtc.HasValue ? Asset.EnsureUtc(scheduledDueAtUtc.Value) : null;
        ValidateScheduleDates(ScheduledStartAtUtc, normDue);

        if (Status == WorkOrderStatus.Triaged && Priority == priority && ScheduledDueAtUtc == normDue)
        {
            return false;
        }

        var timestamp = Asset.EnsureUtc(utcNow);
        Priority = priority;
        ScheduledDueAtUtc = normDue;
        Status = WorkOrderStatus.Triaged;
        TriagedAtUtc ??= timestamp;
        UpdatedAtUtc = timestamp;
        Version++;
        return true;
    }

    public bool Assign(Guid assigneeUserId, DateTime utcNow)
    {
        if (assigneeUserId == Guid.Empty) throw new ArgumentException("AssigneeUserId must not be empty.", nameof(assigneeUserId));
        if (Status is not (WorkOrderStatus.Open or WorkOrderStatus.Triaged or WorkOrderStatus.Assigned or WorkOrderStatus.OnHold or WorkOrderStatus.Reopened))
        {
            throw new InvalidOperationException($"Cannot assign work order in status '{Status}'.");
        }

        if (Status == WorkOrderStatus.Assigned && AssignedToUserId == assigneeUserId)
        {
            return false;
        }

        var timestamp = Asset.EnsureUtc(utcNow);
        AssignedToUserId = assigneeUserId;
        AssignedAtUtc = timestamp;
        if (Status is WorkOrderStatus.Open or WorkOrderStatus.Triaged or WorkOrderStatus.Reopened or WorkOrderStatus.OnHold)
        {
            Status = WorkOrderStatus.Assigned;
            HoldReason = null;
        }

        UpdatedAtUtc = timestamp;
        Version++;
        return true;
    }

    public void StartWork(Guid actorUserId, DateTime utcNow)
    {
        if (actorUserId == Guid.Empty) throw new ArgumentException("ActorUserId must not be empty.", nameof(actorUserId));
        if (Status is not (WorkOrderStatus.Assigned or WorkOrderStatus.Reopened))
        {
            throw new InvalidOperationException($"Cannot start work when status is '{Status}'.");
        }

        if (!AssignedToUserId.HasValue)
        {
            throw new InvalidOperationException("Work order must be assigned before starting work.");
        }

        var timestamp = Asset.EnsureUtc(utcNow);
        Status = WorkOrderStatus.InProgress;
        ActualStartedAtUtc ??= timestamp;
        UpdatedAtUtc = timestamp;
        Version++;
    }

    public void PutOnHold(string reason, DateTime utcNow)
    {
        if (Status is not (WorkOrderStatus.Assigned or WorkOrderStatus.InProgress))
        {
            throw new InvalidOperationException($"Cannot put work order on hold when status is '{Status}'.");
        }

        HoldReason = Site.ValidateRequiredText(reason, MaxReasonLength, nameof(reason));
        Status = WorkOrderStatus.OnHold;
        UpdatedAtUtc = Asset.EnsureUtc(utcNow);
        Version++;
    }

    public void ResumeWork(DateTime utcNow)
    {
        if (Status != WorkOrderStatus.OnHold)
        {
            throw new InvalidOperationException($"Cannot resume work when status is '{Status}'.");
        }

        var timestamp = Asset.EnsureUtc(utcNow);
        Status = WorkOrderStatus.InProgress;
        HoldReason = null;
        ActualStartedAtUtc ??= timestamp;
        UpdatedAtUtc = timestamp;
        Version++;
    }

    public void SubmitResolution(
        string resolutionSummary,
        int laborMinutes,
        decimal laborCost,
        decimal partsCost,
        DateTime utcNow)
    {
        if (Status != WorkOrderStatus.InProgress)
        {
            throw new InvalidOperationException($"Cannot submit resolution when status is '{Status}'.");
        }

        ValidateLaborAndCosts(laborMinutes, laborCost, partsCost);
        var timestamp = Asset.EnsureUtc(utcNow);

        ResolutionSummary = Site.ValidateRequiredText(resolutionSummary, MaxSummaryLength, nameof(resolutionSummary));
        LaborMinutes = laborMinutes;
        LaborCost = laborCost;
        PartsCost = partsCost > 0m ? partsCost : PartsCost;
        CompletedAtUtc = timestamp;
        Status = WorkOrderStatus.PendingVerification;
        UpdatedAtUtc = timestamp;
        Version++;
    }

    public void VerifyAndClose(Guid verifierUserId, string? verificationNotes, DateTime utcNow)
    {
        if (verifierUserId == Guid.Empty) throw new ArgumentException("VerifierUserId must not be empty.", nameof(verifierUserId));
        if (Status != WorkOrderStatus.PendingVerification)
        {
            throw new InvalidOperationException($"Cannot verify work order when status is '{Status}'.");
        }

        if (AssignedToUserId.HasValue && AssignedToUserId.Value == verifierUserId)
        {
            throw new InvalidOperationException("Separation of duties: the assigned technician cannot verify their own work order resolution.");
        }

        var timestamp = Asset.EnsureUtc(utcNow);
        VerifiedByUserId = verifierUserId;
        VerificationNotes = Site.ValidateOptionalText(verificationNotes, MaxSummaryLength, nameof(verificationNotes));
        VerifiedAtUtc = timestamp;
        ClosedAtUtc = timestamp;
        Status = WorkOrderStatus.Closed;
        UpdatedAtUtc = timestamp;
        Version++;
    }

    public void Reopen(string reason, DateTime utcNow)
    {
        if (Status is not (WorkOrderStatus.PendingVerification or WorkOrderStatus.Closed))
        {
            throw new InvalidOperationException($"Cannot reopen work order when status is '{Status}'.");
        }

        var timestamp = Asset.EnsureUtc(utcNow);
        ReopenReason = Site.ValidateRequiredText(reason, MaxReasonLength, nameof(reason));
        ClosedAtUtc = null;
        VerifiedAtUtc = null;
        VerifiedByUserId = null;
        Status = WorkOrderStatus.Reopened;
        UpdatedAtUtc = timestamp;
        Version++;
    }

    public void Cancel(string reason, DateTime utcNow)
    {
        if (Status is WorkOrderStatus.Closed or WorkOrderStatus.Cancelled)
        {
            throw new InvalidOperationException($"Cannot cancel work order when status is '{Status}'.");
        }

        var timestamp = Asset.EnsureUtc(utcNow);
        CancellationReason = Site.ValidateRequiredText(reason, MaxReasonLength, nameof(reason));
        CancelledAtUtc = timestamp;
        Status = WorkOrderStatus.Cancelled;
        UpdatedAtUtc = timestamp;
        Version++;
    }

    public void AddPartsCost(decimal delta, DateTime utcNow)
    {
        if (delta < 0m) throw new ArgumentOutOfRangeException(nameof(delta), "Parts cost delta cannot be negative.");
        if (delta == 0m) return;

        PartsCost = decimal.Round(PartsCost + delta, 4, MidpointRounding.AwayFromZero);
        UpdatedAtUtc = Asset.EnsureUtc(utcNow);
        Version++;
    }
}

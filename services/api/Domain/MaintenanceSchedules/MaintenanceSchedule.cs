namespace MaintenX.Api.Domain.MaintenanceSchedules;

using System.ComponentModel.DataAnnotations.Schema;
using System.Text.RegularExpressions;
using MaintenX.Api.Domain.Assets;
using MaintenX.Api.Domain.Tenants;
using MaintenX.Api.Domain.WorkOrders;

/// <summary>
/// Tenant-scoped preventive maintenance schedule aggregate (FR-010, FR-011).
/// </summary>
public sealed class MaintenanceSchedule : ITenantEntity
{
    public const int MaxCodeLength = 32;
    public const int MaxTitleLength = 200;
    public const int MaxDescriptionLength = 4000;
    public const int MaxSafetyGuidelinesLength = 4000;
    public const int MaxFailureReasonLength = 500;
    public const int MaxLeadTimeDays = 90;

    private static readonly Regex CodePattern = new(
        @"^[A-Z0-9][A-Z0-9\-_]{0,31}$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public Guid Id { get; private set; }
    public Guid TenantId { get; private set; }
    public string Code { get; private set; } = string.Empty;
    public string Title { get; private set; } = string.Empty;
    public string Description { get; private set; } = string.Empty;
    public string? SafetyGuidelines { get; private set; }

    public MaintenanceScheduleStatus Status { get; private set; } = MaintenanceScheduleStatus.Draft;
    public MaintenanceRecurrenceType RecurrenceType { get; private set; }

    public WorkOrderCategory WorkOrderCategory { get; private set; } = WorkOrderCategory.General;
    public WorkOrderPriority WorkOrderPriority { get; private set; } = WorkOrderPriority.Medium;
    public int? EstimatedDurationMinutes { get; private set; }
    public int LeadTimeDays { get; private set; }

    public Guid SiteId { get; private set; }
    public Guid? BuildingId { get; private set; }
    public Guid? FloorId { get; private set; }
    public Guid? FacilityUnitId { get; private set; }
    public Guid? AssetId { get; private set; }

    public Guid? ChecklistId { get; private set; }
    public Guid? DefaultTechnicianTeamId { get; private set; }
    public Guid? DefaultAssignedToUserId { get; private set; }

    public CalendarRecurrenceFrequency? CalendarFrequency { get; private set; }
    public int? CalendarInterval { get; private set; }
    public int? CalendarDaysOfWeekMask { get; private set; }
    public int? CalendarDayOfMonth { get; private set; }
    public int? CalendarMonthOfYear { get; private set; }
    public int? CalendarTimeOfDayMinutes { get; private set; }
    public string? CalendarTimeZoneId { get; private set; }
    public int? CalendarMaxCatchUpOccurrences { get; private set; }

    public EquipmentMeterUnit? RuntimeMeterUnit { get; private set; }
    public decimal? RuntimeThresholdInterval { get; private set; }
    public decimal? RuntimeStartingBaselineReading { get; private set; }
    public int? RuntimeMaxOccurrencesPerBatch { get; private set; }

    [NotMapped]
    public CalendarRecurrenceRule? CalendarRule
    {
        get => CalendarFrequency.HasValue
            ? CalendarRecurrenceRule.Create(
                CalendarFrequency.Value,
                CalendarInterval ?? 1,
                CalendarDaysOfWeekMask ?? 0,
                CalendarDayOfMonth,
                CalendarMonthOfYear,
                CalendarTimeOfDayMinutes ?? 480,
                CalendarTimeZoneId ?? "UTC",
                CalendarMaxCatchUpOccurrences ?? CalendarRecurrenceRule.DefaultMaxCatchUpOccurrences)
            : null;
        private set
        {
            if (value is null)
            {
                CalendarFrequency = null;
                CalendarInterval = null;
                CalendarDaysOfWeekMask = null;
                CalendarDayOfMonth = null;
                CalendarMonthOfYear = null;
                CalendarTimeOfDayMinutes = null;
                CalendarTimeZoneId = null;
                CalendarMaxCatchUpOccurrences = null;
            }
            else
            {
                CalendarFrequency = value.Frequency;
                CalendarInterval = value.Interval;
                CalendarDaysOfWeekMask = value.DaysOfWeekMask;
                CalendarDayOfMonth = value.DayOfMonth;
                CalendarMonthOfYear = value.MonthOfYear;
                CalendarTimeOfDayMinutes = value.TimeOfDayMinutes;
                CalendarTimeZoneId = value.TimeZoneId;
                CalendarMaxCatchUpOccurrences = value.MaxCatchUpOccurrences;
            }
        }
    }

    [NotMapped]
    public RuntimeRecurrenceRule? RuntimeRule
    {
        get => RuntimeMeterUnit.HasValue && RuntimeThresholdInterval.HasValue
            ? RuntimeRecurrenceRule.Create(
                RuntimeMeterUnit.Value,
                RuntimeThresholdInterval.Value,
                RuntimeStartingBaselineReading ?? 0m,
                RuntimeMaxOccurrencesPerBatch ?? RuntimeRecurrenceRule.MaxAllowedOccurrencesPerBatch)
            : null;
        private set
        {
            if (value is null)
            {
                RuntimeMeterUnit = null;
                RuntimeThresholdInterval = null;
                RuntimeStartingBaselineReading = null;
                RuntimeMaxOccurrencesPerBatch = null;
            }
            else
            {
                RuntimeMeterUnit = value.MeterUnit;
                RuntimeThresholdInterval = value.ThresholdInterval;
                RuntimeStartingBaselineReading = value.StartingBaselineReading;
                RuntimeMaxOccurrencesPerBatch = value.MaxOccurrencesPerBatch;
            }
        }
    }

    public DateTime StartAtUtc { get; private set; }
    public DateTime? EndAtUtc { get; private set; }
    public DateTime? NextDueAtUtc { get; private set; }
    public DateTime? LastGeneratedAtUtc { get; private set; }
    public long LastOccurrenceSequence { get; private set; }

    public decimal? NextRuntimeThreshold { get; private set; }
    public int RuntimeEpoch { get; private set; } = 1;

    public DateTime? PausedAtUtc { get; private set; }
    public DateTime? ArchivedAtUtc { get; private set; }
    public DateTime? LastFailureAtUtc { get; private set; }
    public int ConsecutiveFailureCount { get; private set; }
    public string? LastFailureReason { get; private set; }

    public Guid CreatedByUserId { get; private set; }
    public DateTime CreatedAtUtc { get; private set; }
    public DateTime UpdatedAtUtc { get; private set; }
    public long Version { get; private set; }

    public MaintenanceSchedule()
    {
    }

    public static string NormalizeAndValidateCode(string code, string paramName = "code")
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(code, paramName);
        var normalized = code.Trim().ToUpperInvariant();
        if (normalized.Length > MaxCodeLength || !CodePattern.IsMatch(normalized))
        {
            throw new ArgumentException(
                $"Schedule code '{normalized}' must be 1-{MaxCodeLength} uppercase alphanumeric characters, hyphens, or underscores, starting with alphanumeric.",
                paramName);
        }

        return normalized;
    }

    public static MaintenanceSchedule CreateCalendar(
        Guid tenantId,
        string code,
        string title,
        string description,
        string? safetyGuidelines,
        WorkOrderCategory category,
        WorkOrderPriority priority,
        int? estimatedDurationMinutes,
        int leadTimeDays,
        Guid siteId,
        Guid? buildingId,
        Guid? floorId,
        Guid? facilityUnitId,
        Guid? assetId,
        Guid? checklistId,
        Guid? defaultTechnicianTeamId,
        Guid? defaultAssignedToUserId,
        CalendarRecurrenceRule calendarRule,
        DateTime startAtUtc,
        DateTime? endAtUtc,
        Guid createdByUserId,
        DateTime utcNow,
        bool activateImmediately = false,
        DateTime? initialNextDueAtUtc = null)
    {
        ArgumentNullException.ThrowIfNull(calendarRule);
        var schedule = CreateBase(
            tenantId, code, title, description, safetyGuidelines,
            MaintenanceRecurrenceType.Calendar, category, priority,
            estimatedDurationMinutes, leadTimeDays,
            siteId, buildingId, floorId, facilityUnitId, assetId,
            checklistId, defaultTechnicianTeamId, defaultAssignedToUserId,
            startAtUtc, endAtUtc, createdByUserId, utcNow);

        schedule.CalendarRule = calendarRule;
        if (activateImmediately)
        {
            schedule.Activate(initialNextDueAtUtc ?? schedule.StartAtUtc, utcNow);
        }

        return schedule;
    }

    public static MaintenanceSchedule CreateRuntime(
        Guid tenantId,
        string code,
        string title,
        string description,
        string? safetyGuidelines,
        WorkOrderCategory category,
        WorkOrderPriority priority,
        int? estimatedDurationMinutes,
        Guid siteId,
        Guid? buildingId,
        Guid? floorId,
        Guid? facilityUnitId,
        Guid assetId,
        Guid? checklistId,
        Guid? defaultTechnicianTeamId,
        Guid? defaultAssignedToUserId,
        RuntimeRecurrenceRule runtimeRule,
        DateTime startAtUtc,
        DateTime? endAtUtc,
        Guid createdByUserId,
        DateTime utcNow,
        bool activateImmediately = false)
    {
        ArgumentNullException.ThrowIfNull(runtimeRule);
        if (assetId == Guid.Empty)
            throw new ArgumentException("Runtime recurrence schedules must target a specific equipment asset.", nameof(assetId));

        var schedule = CreateBase(
            tenantId, code, title, description, safetyGuidelines,
            MaintenanceRecurrenceType.Runtime, category, priority,
            estimatedDurationMinutes, 0,
            siteId, buildingId, floorId, facilityUnitId, assetId,
            checklistId, defaultTechnicianTeamId, defaultAssignedToUserId,
            startAtUtc, endAtUtc, createdByUserId, utcNow);

        schedule.RuntimeRule = runtimeRule;
        schedule.NextRuntimeThreshold = runtimeRule.StartingBaselineReading + runtimeRule.ThresholdInterval;
        if (activateImmediately)
        {
            schedule.Activate(null, utcNow);
        }

        return schedule;
    }

    private static MaintenanceSchedule CreateBase(
        Guid tenantId,
        string code,
        string title,
        string description,
        string? safetyGuidelines,
        MaintenanceRecurrenceType recurrenceType,
        WorkOrderCategory category,
        WorkOrderPriority priority,
        int? estimatedDurationMinutes,
        int leadTimeDays,
        Guid siteId,
        Guid? buildingId,
        Guid? floorId,
        Guid? facilityUnitId,
        Guid? assetId,
        Guid? checklistId,
        Guid? defaultTechnicianTeamId,
        Guid? defaultAssignedToUserId,
        DateTime startAtUtc,
        DateTime? endAtUtc,
        Guid createdByUserId,
        DateTime utcNow)
    {
        if (tenantId == Guid.Empty) throw new ArgumentException("TenantId is required.", nameof(tenantId));
        if (siteId == Guid.Empty) throw new ArgumentException("SiteId is required.", nameof(siteId));
        if (createdByUserId == Guid.Empty) throw new ArgumentException("CreatedByUserId is required.", nameof(createdByUserId));
        if (!Enum.IsDefined(category)) throw new ArgumentOutOfRangeException(nameof(category));
        if (!Enum.IsDefined(priority)) throw new ArgumentOutOfRangeException(nameof(priority));
        if (estimatedDurationMinutes.HasValue && estimatedDurationMinutes.Value <= 0)
            throw new ArgumentOutOfRangeException(nameof(estimatedDurationMinutes), "Estimated duration must be positive.");
        if (leadTimeDays < 0 || leadTimeDays > MaxLeadTimeDays)
            throw new ArgumentOutOfRangeException(nameof(leadTimeDays), $"LeadTimeDays must be between 0 and {MaxLeadTimeDays}.");

        var start = MaintenanceDomainHelpers.EnsureUtc(startAtUtc, nameof(startAtUtc));
        var end = endAtUtc.HasValue ? MaintenanceDomainHelpers.EnsureUtc(endAtUtc.Value, nameof(endAtUtc)) : (DateTime?)null;
        if (end.HasValue && end.Value <= start)
            throw new ArgumentException("EndAtUtc must be after StartAtUtc.", nameof(endAtUtc));

        var now = MaintenanceDomainHelpers.EnsureUtc(utcNow, nameof(utcNow));

        return new MaintenanceSchedule
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            Code = NormalizeAndValidateCode(code),
            Title = MaintenanceDomainHelpers.NormalizeRequiredText(title, MaxTitleLength, nameof(title)),
            Description = MaintenanceDomainHelpers.NormalizeRequiredText(description, MaxDescriptionLength, nameof(description)),
            SafetyGuidelines = MaintenanceDomainHelpers.NormalizeOptionalText(safetyGuidelines, MaxSafetyGuidelinesLength, nameof(safetyGuidelines)),
            Status = MaintenanceScheduleStatus.Draft,
            RecurrenceType = recurrenceType,
            WorkOrderCategory = category,
            WorkOrderPriority = priority,
            EstimatedDurationMinutes = estimatedDurationMinutes,
            LeadTimeDays = leadTimeDays,
            SiteId = siteId,
            BuildingId = buildingId,
            FloorId = floorId,
            FacilityUnitId = facilityUnitId,
            AssetId = assetId,
            ChecklistId = checklistId,
            DefaultTechnicianTeamId = defaultTechnicianTeamId,
            DefaultAssignedToUserId = defaultAssignedToUserId,
            StartAtUtc = start,
            EndAtUtc = end,
            CreatedByUserId = createdByUserId,
            CreatedAtUtc = now,
            UpdatedAtUtc = now,
            Version = 1
        };
    }

    public void UpdateMetadata(
        string title,
        string description,
        string? safetyGuidelines,
        WorkOrderCategory category,
        WorkOrderPriority priority,
        int? estimatedDurationMinutes,
        int leadTimeDays,
        Guid? checklistId,
        Guid? defaultTechnicianTeamId,
        Guid? defaultAssignedToUserId,
        DateTime? endAtUtc,
        DateTime utcNow)
    {
        if (Status == MaintenanceScheduleStatus.Archived)
            throw new InvalidOperationException("Cannot modify an archived maintenance schedule.");
        if (!Enum.IsDefined(category)) throw new ArgumentOutOfRangeException(nameof(category));
        if (!Enum.IsDefined(priority)) throw new ArgumentOutOfRangeException(nameof(priority));
        if (estimatedDurationMinutes.HasValue && estimatedDurationMinutes.Value <= 0)
            throw new ArgumentOutOfRangeException(nameof(estimatedDurationMinutes), "Estimated duration must be positive.");
        if (leadTimeDays < 0 || leadTimeDays > MaxLeadTimeDays)
            throw new ArgumentOutOfRangeException(nameof(leadTimeDays), $"LeadTimeDays must be between 0 and {MaxLeadTimeDays}.");

        var end = endAtUtc.HasValue ? MaintenanceDomainHelpers.EnsureUtc(endAtUtc.Value, nameof(endAtUtc)) : (DateTime?)null;
        if (end.HasValue && end.Value <= StartAtUtc)
            throw new ArgumentException("EndAtUtc must be after StartAtUtc.", nameof(endAtUtc));

        var now = MaintenanceDomainHelpers.EnsureUtc(utcNow, nameof(utcNow));
        Title = MaintenanceDomainHelpers.NormalizeRequiredText(title, MaxTitleLength, nameof(title));
        Description = MaintenanceDomainHelpers.NormalizeRequiredText(description, MaxDescriptionLength, nameof(description));
        SafetyGuidelines = MaintenanceDomainHelpers.NormalizeOptionalText(safetyGuidelines, MaxSafetyGuidelinesLength, nameof(safetyGuidelines));
        WorkOrderCategory = category;
        WorkOrderPriority = priority;
        EstimatedDurationMinutes = estimatedDurationMinutes;
        LeadTimeDays = RecurrenceType == MaintenanceRecurrenceType.Calendar ? leadTimeDays : 0;
        ChecklistId = checklistId;
        DefaultTechnicianTeamId = defaultTechnicianTeamId;
        DefaultAssignedToUserId = defaultAssignedToUserId;
        EndAtUtc = end;
        UpdatedAtUtc = now;
        Version++;
    }

    public void UpdateCalendarRule(CalendarRecurrenceRule rule, DateTime? nextDueAtUtc, DateTime utcNow)
    {
        ArgumentNullException.ThrowIfNull(rule);
        if (RecurrenceType != MaintenanceRecurrenceType.Calendar)
            throw new InvalidOperationException("Cannot assign a calendar rule to a runtime schedule.");
        if (Status == MaintenanceScheduleStatus.Archived)
            throw new InvalidOperationException("Cannot modify an archived maintenance schedule.");

        CalendarRule = rule;
        if (nextDueAtUtc.HasValue)
        {
            NextDueAtUtc = MaintenanceDomainHelpers.EnsureUtc(nextDueAtUtc.Value, nameof(nextDueAtUtc));
        }

        UpdatedAtUtc = MaintenanceDomainHelpers.EnsureUtc(utcNow, nameof(utcNow));
        Version++;
    }

    public void UpdateRuntimeRule(RuntimeRecurrenceRule rule, decimal? nextRuntimeThreshold, DateTime utcNow)
    {
        ArgumentNullException.ThrowIfNull(rule);
        if (RecurrenceType != MaintenanceRecurrenceType.Runtime)
            throw new InvalidOperationException("Cannot assign a runtime rule to a calendar schedule.");
        if (Status == MaintenanceScheduleStatus.Archived)
            throw new InvalidOperationException("Cannot modify an archived maintenance schedule.");

        RuntimeRule = rule;
        NextRuntimeThreshold = nextRuntimeThreshold ?? (rule.StartingBaselineReading + rule.ThresholdInterval);
        UpdatedAtUtc = MaintenanceDomainHelpers.EnsureUtc(utcNow, nameof(utcNow));
        Version++;
    }

    public void Activate(DateTime? nextDueAtUtc, DateTime utcNow)
    {
        if (Status == MaintenanceScheduleStatus.Archived)
            throw new InvalidOperationException("Cannot activate an archived maintenance schedule.");
        if (Status == MaintenanceScheduleStatus.Active) return;

        if (RecurrenceType == MaintenanceRecurrenceType.Calendar)
        {
            if (CalendarRule is null)
                throw new InvalidOperationException("Calendar schedule requires a calendar recurrence rule before activation.");
            NextDueAtUtc = MaintenanceDomainHelpers.EnsureUtc(nextDueAtUtc ?? StartAtUtc, nameof(nextDueAtUtc));
        }
        else if (RuntimeRule is null)
        {
            throw new InvalidOperationException("Runtime schedule requires a runtime recurrence rule before activation.");
        }

        Status = MaintenanceScheduleStatus.Active;
        PausedAtUtc = null;
        UpdatedAtUtc = MaintenanceDomainHelpers.EnsureUtc(utcNow, nameof(utcNow));
        Version++;
    }

    public bool Pause(DateTime utcNow)
    {
        if (Status == MaintenanceScheduleStatus.Archived)
            throw new InvalidOperationException("Cannot pause an archived maintenance schedule.");
        if (Status == MaintenanceScheduleStatus.Paused) return false;
        if (Status != MaintenanceScheduleStatus.Active)
            throw new InvalidOperationException("Only active schedules can be paused.");

        var now = MaintenanceDomainHelpers.EnsureUtc(utcNow, nameof(utcNow));
        Status = MaintenanceScheduleStatus.Paused;
        PausedAtUtc = now;
        UpdatedAtUtc = now;
        Version++;
        return true;
    }

    public bool Resume(DateTime? nextDueAtUtc, DateTime utcNow)
    {
        if (Status == MaintenanceScheduleStatus.Archived)
            throw new InvalidOperationException("Cannot resume an archived maintenance schedule.");
        if (Status == MaintenanceScheduleStatus.Active) return false;
        if (Status != MaintenanceScheduleStatus.Paused)
            throw new InvalidOperationException("Only paused schedules can be resumed.");

        if (RecurrenceType == MaintenanceRecurrenceType.Calendar && nextDueAtUtc.HasValue)
        {
            NextDueAtUtc = MaintenanceDomainHelpers.EnsureUtc(nextDueAtUtc.Value, nameof(nextDueAtUtc));
        }

        Status = MaintenanceScheduleStatus.Active;
        PausedAtUtc = null;
        ConsecutiveFailureCount = 0;
        LastFailureReason = null;
        UpdatedAtUtc = MaintenanceDomainHelpers.EnsureUtc(utcNow, nameof(utcNow));
        Version++;
        return true;
    }

    public bool Archive(DateTime utcNow)
    {
        if (Status == MaintenanceScheduleStatus.Archived) return false;
        var now = MaintenanceDomainHelpers.EnsureUtc(utcNow, nameof(utcNow));
        Status = MaintenanceScheduleStatus.Archived;
        NextDueAtUtc = null;
        ArchivedAtUtc = now;
        UpdatedAtUtc = now;
        Version++;
        return true;
    }

    public void RecordGeneratedOccurrence(DateTime? nextDueAtUtc, long sequenceNumber, DateTime generatedAtUtc)
    {
        var now = MaintenanceDomainHelpers.EnsureUtc(generatedAtUtc, nameof(generatedAtUtc));
        LastGeneratedAtUtc = now;
        LastOccurrenceSequence = Math.Max(LastOccurrenceSequence, sequenceNumber);
        NextDueAtUtc = nextDueAtUtc.HasValue ? MaintenanceDomainHelpers.EnsureUtc(nextDueAtUtc.Value, nameof(nextDueAtUtc)) : null;
        ConsecutiveFailureCount = 0;
        LastFailureReason = null;
        LastFailureAtUtc = null;
        UpdatedAtUtc = now;
        Version++;
    }

    public void AdvanceRuntimeThreshold(decimal newThreshold, int epoch, long sequenceNumber, DateTime generatedAtUtc)
    {
        if (RecurrenceType != MaintenanceRecurrenceType.Runtime)
            throw new InvalidOperationException("Only runtime schedules can advance runtime thresholds.");
        if (epoch < RuntimeEpoch)
            throw new ArgumentOutOfRangeException(nameof(epoch), "Epoch cannot move backward.");

        var now = MaintenanceDomainHelpers.EnsureUtc(generatedAtUtc, nameof(generatedAtUtc));
        RuntimeEpoch = epoch;
        NextRuntimeThreshold = decimal.Round(newThreshold, 4, MidpointRounding.AwayFromZero);
        LastGeneratedAtUtc = now;
        LastOccurrenceSequence = Math.Max(LastOccurrenceSequence, sequenceNumber);
        ConsecutiveFailureCount = 0;
        LastFailureReason = null;
        LastFailureAtUtc = null;
        UpdatedAtUtc = now;
        Version++;
    }

    public void ResetRuntimeEpoch(int newEpoch, decimal newThreshold, DateTime utcNow)
    {
        if (RecurrenceType != MaintenanceRecurrenceType.Runtime)
            throw new InvalidOperationException("Only runtime schedules can reset runtime epochs.");
        if (newEpoch <= RuntimeEpoch)
            throw new ArgumentOutOfRangeException(nameof(newEpoch), "New epoch must exceed current RuntimeEpoch.");

        var now = MaintenanceDomainHelpers.EnsureUtc(utcNow, nameof(utcNow));
        RuntimeEpoch = newEpoch;
        NextRuntimeThreshold = decimal.Round(newThreshold, 4, MidpointRounding.AwayFromZero);
        UpdatedAtUtc = now;
        Version++;
    }

    public void RecordGenerationFailure(string reason, DateTime utcNow)
    {
        var now = MaintenanceDomainHelpers.EnsureUtc(utcNow, nameof(utcNow));
        ConsecutiveFailureCount++;
        LastFailureAtUtc = now;
        LastFailureReason = MaintenanceDomainHelpers.NormalizeRequiredText(reason, MaxFailureReasonLength, nameof(reason));
        UpdatedAtUtc = now;
        Version++;
    }
}

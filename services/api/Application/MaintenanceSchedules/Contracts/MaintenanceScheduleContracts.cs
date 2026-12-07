namespace MaintenX.Api.Application.MaintenanceSchedules.Contracts;

using MaintenX.Api.Domain.MaintenanceSchedules;
using MaintenX.Api.Domain.WorkOrders;

public sealed record CalendarRecurrenceRuleRequest(
    CalendarRecurrenceFrequency Frequency,
    int Interval = 1,
    int DaysOfWeekMask = 0,
    int? DayOfMonth = null,
    int? MonthOfYear = null,
    int TimeOfDayMinutes = 480,
    string? TimeZoneId = "UTC",
    int MaxCatchUpOccurrences = 12);

public sealed record RuntimeRecurrenceRuleRequest(
    EquipmentMeterUnit MeterUnit,
    decimal ThresholdInterval,
    decimal StartingBaselineReading = 0m,
    int MaxOccurrencesPerBatch = 20);

public sealed record CreateMaintenanceScheduleRequest(
    string Code,
    string Title,
    string Description,
    MaintenanceRecurrenceType RecurrenceType,
    Guid SiteId,
    DateTime StartAtUtc,
    WorkOrderCategory WorkOrderCategory = WorkOrderCategory.General,
    WorkOrderPriority WorkOrderPriority = WorkOrderPriority.Medium,
    int? EstimatedDurationMinutes = null,
    int LeadTimeDays = 0,
    string? SafetyGuidelines = null,
    Guid? BuildingId = null,
    Guid? FloorId = null,
    Guid? FacilityUnitId = null,
    Guid? AssetId = null,
    Guid? ChecklistId = null,
    Guid? DefaultTechnicianTeamId = null,
    Guid? DefaultAssignedToUserId = null,
    CalendarRecurrenceRuleRequest? CalendarRule = null,
    RuntimeRecurrenceRuleRequest? RuntimeRule = null,
    DateTime? EndAtUtc = null,
    bool ActivateImmediately = true);

public sealed record UpdateMaintenanceScheduleRequest(
    string Title,
    string Description,
    long ExpectedVersion,
    WorkOrderCategory WorkOrderCategory = WorkOrderCategory.General,
    WorkOrderPriority WorkOrderPriority = WorkOrderPriority.Medium,
    int? EstimatedDurationMinutes = null,
    int LeadTimeDays = 0,
    string? SafetyGuidelines = null,
    Guid? ChecklistId = null,
    Guid? DefaultTechnicianTeamId = null,
    Guid? DefaultAssignedToUserId = null,
    CalendarRecurrenceRuleRequest? CalendarRule = null,
    RuntimeRecurrenceRuleRequest? RuntimeRule = null,
    DateTime? EndAtUtc = null);

public sealed record MaintenanceScheduleQueryParameters(
    Guid? SiteId = null,
    Guid? AssetId = null,
    MaintenanceScheduleStatus? Status = null,
    MaintenanceRecurrenceType? RecurrenceType = null,
    string? Search = null,
    int Page = 1,
    int PageSize = 25);

public sealed record CalendarRecurrenceRuleResponse(
    string Frequency,
    int Interval,
    int DaysOfWeekMask,
    int? DayOfMonth,
    int? MonthOfYear,
    int TimeOfDayMinutes,
    string TimeZoneId,
    int MaxCatchUpOccurrences);

public sealed record RuntimeRecurrenceRuleResponse(
    string MeterUnit,
    decimal ThresholdInterval,
    decimal StartingBaselineReading,
    int MaxOccurrencesPerBatch);

public sealed record MaintenanceScheduleResponse(
    Guid Id,
    Guid TenantId,
    string Code,
    string Title,
    string Description,
    string? SafetyGuidelines,
    string Status,
    string RecurrenceType,
    string WorkOrderCategory,
    string WorkOrderPriority,
    int? EstimatedDurationMinutes,
    int LeadTimeDays,
    Guid SiteId,
    Guid? BuildingId,
    Guid? FloorId,
    Guid? FacilityUnitId,
    Guid? AssetId,
    Guid? ChecklistId,
    Guid? DefaultTechnicianTeamId,
    Guid? DefaultAssignedToUserId,
    CalendarRecurrenceRuleResponse? CalendarRule,
    RuntimeRecurrenceRuleResponse? RuntimeRule,
    DateTime StartAtUtc,
    DateTime? EndAtUtc,
    DateTime? NextDueAtUtc,
    DateTime? LastGeneratedAtUtc,
    long LastOccurrenceSequence,
    decimal? NextRuntimeThreshold,
    int RuntimeEpoch,
    DateTime? PausedAtUtc,
    DateTime? ArchivedAtUtc,
    int ConsecutiveFailureCount,
    string? LastFailureReason,
    DateTime CreatedAtUtc,
    DateTime UpdatedAtUtc,
    long Version);

public sealed record MaintenanceScheduleOccurrenceResponse(
    Guid Id,
    Guid ScheduleId,
    string OccurrenceKey,
    long SequenceNumber,
    DateTime ScheduledDueAtUtc,
    decimal? TriggerMeterValue,
    string Status,
    Guid? GeneratedWorkOrderId,
    string? FailureReason,
    DateTime CreatedAtUtc,
    DateTime? ProcessedAtUtc);

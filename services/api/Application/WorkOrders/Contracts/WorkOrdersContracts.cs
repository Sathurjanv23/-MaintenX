namespace MaintenX.Api.Application.WorkOrders.Contracts;

using MaintenX.Api.Domain.WorkOrders;

public sealed record WorkOrderQueryParameters(
    int Page = 1,
    int PageSize = 25,
    string? Search = null,
    WorkOrderStatus? Status = null,
    WorkOrderPriority? Priority = null,
    WorkOrderCategory? Category = null,
    Guid? SiteId = null,
    Guid? AssetId = null,
    Guid? AssignedToUserId = null,
    Guid? RequesterUserId = null,
    string? SortBy = null,
    bool SortDescending = false);

public sealed record WorkOrderResponse(
    Guid Id,
    Guid TenantId,
    string ReferenceNumber,
    string Title,
    string Description,
    string Category,
    string Priority,
    string Status,
    Guid RequesterUserId,
    Guid? AssignedToUserId,
    Guid SiteId,
    string SiteCode,
    string SiteName,
    Guid? BuildingId,
    Guid? FloorId,
    Guid? FacilityUnitId,
    Guid? AssetId,
    string? AssetTag,
    string? AssetName,
    DateTime ReportedAtUtc,
    DateTime? TriagedAtUtc,
    DateTime? AssignedAtUtc,
    DateTime? ScheduledStartAtUtc,
    DateTime? ScheduledDueAtUtc,
    DateTime? ActualStartedAtUtc,
    DateTime? CompletedAtUtc,
    DateTime? VerifiedAtUtc,
    Guid? VerifiedByUserId,
    DateTime? ClosedAtUtc,
    DateTime? CancelledAtUtc,
    string? ResolutionSummary,
    string? VerificationNotes,
    string? CancellationReason,
    string? HoldReason,
    string? ReopenReason,
    int LaborMinutes,
    decimal LaborCost,
    decimal PartsCost,
    DateTime CreatedAtUtc,
    DateTime UpdatedAtUtc,
    long Version,
    Guid? MaintenanceScheduleId = null,
    Guid? MaintenanceScheduleOccurrenceId = null,
    Guid? AssignedTeamId = null,
    string? SafetyGuidelines = null,
    string? ChecklistSnapshotJson = null);

public sealed record CreatePreventiveWorkOrderCommand(
    Guid TenantId,
    Guid ScheduleId,
    Guid OccurrenceId,
    string IdempotencyKey,
    Guid SystemActorUserId,
    string Title,
    string Description,
    WorkOrderCategory Category,
    WorkOrderPriority Priority,
    Guid SiteId,
    Guid? BuildingId = null,
    Guid? FloorId = null,
    Guid? FacilityUnitId = null,
    Guid? AssetId = null,
    DateTime? ScheduledStartAtUtc = null,
    DateTime? ScheduledDueAtUtc = null,
    Guid? AssignedToUserId = null,
    Guid? AssignedTeamId = null,
    string? SafetyGuidelines = null,
    string? ChecklistSnapshotJson = null,
    string? CorrelationId = null);

public sealed record CreateWorkOrderRequest(
    string Title,
    string Description,
    WorkOrderCategory Category,
    WorkOrderPriority Priority,
    Guid SiteId,
    Guid? BuildingId = null,
    Guid? FloorId = null,
    Guid? FacilityUnitId = null,
    Guid? AssetId = null,
    DateTime? ScheduledStartAtUtc = null,
    DateTime? ScheduledDueAtUtc = null,
    string? IdempotencyKey = null);

public sealed record UpdateWorkOrderRequest(
    string Title,
    string Description,
    WorkOrderCategory Category,
    long ExpectedVersion,
    DateTime? ScheduledStartAtUtc = null,
    DateTime? ScheduledDueAtUtc = null);

public sealed record TriageWorkOrderRequest(
    WorkOrderPriority Priority,
    long ExpectedVersion,
    DateTime? ScheduledDueAtUtc = null);

public sealed record AssignWorkOrderRequest(
    Guid AssigneeUserId,
    long ExpectedVersion,
    string? Reason = null);

public sealed record WorkOrderActionVersionRequest(long ExpectedVersion);

public sealed record WorkOrderReasonRequest(
    long ExpectedVersion,
    string Reason);

public sealed record SubmitWorkOrderResolutionRequest(
    string ResolutionSummary,
    int LaborMinutes,
    decimal LaborCost,
    decimal PartsCost,
    long ExpectedVersion);

public sealed record VerifyWorkOrderRequest(
    long ExpectedVersion,
    string? VerificationNotes = null);

public sealed record WorkOrderHistoryResponse(
    Guid Id,
    Guid TenantId,
    Guid WorkOrderId,
    Guid ActorUserId,
    string Action,
    string? PreviousStatus,
    string ResultingStatus,
    Guid? PreviousAssigneeUserId,
    Guid? ResultingAssigneeUserId,
    string? Reason,
    DateTime OccurredAtUtc,
    long ResultingVersion,
    string? CorrelationId);

public enum WorkOrderOperationErrorKind
{
    None = 0,
    Validation = 400,
    Forbidden = 403,
    NotFound = 404,
    Conflict = 409
}

public sealed record WorkOrderOperationResult<T>(
    bool IsSuccess,
    T? Data,
    WorkOrderOperationErrorKind ErrorKind,
    string? ErrorCode,
    string? ErrorMessage)
{
    public static WorkOrderOperationResult<T> Ok(T data) => new(true, data, WorkOrderOperationErrorKind.None, null, null);
    public static WorkOrderOperationResult<T> Validation(string message, string code = "VALIDATION_ERROR") => new(false, default, WorkOrderOperationErrorKind.Validation, code, message);
    public static WorkOrderOperationResult<T> Forbidden(string message, string code = "FORBIDDEN") => new(false, default, WorkOrderOperationErrorKind.Forbidden, code, message);
    public static WorkOrderOperationResult<T> NotFound(string message, string code = "NOT_FOUND") => new(false, default, WorkOrderOperationErrorKind.NotFound, code, message);
    public static WorkOrderOperationResult<T> Conflict(string message, string code = "CONFLICT") => new(false, default, WorkOrderOperationErrorKind.Conflict, code, message);
}

public sealed record WorkOrderChecklistItemStateResponse(
    string ChecklistItemKey,
    int SortOrder,
    string Title,
    string? Instructions,
    bool IsRequired,
    bool IsCompleted,
    string? ResponseValue,
    Guid? CompletedByUserId,
    DateTime? CompletedAtUtc,
    long? Version);

public sealed record WorkOrderChecklistResponse(
    Guid WorkOrderId,
    Guid? ChecklistId,
    string? ChecklistName,
    long SnapshotVersion,
    string? SafetyGuidelines,
    bool HasChecklist,
    bool AllRequiredCompleted,
    IReadOnlyList<WorkOrderChecklistItemStateResponse> Items);

public sealed record UpdateWorkOrderChecklistItemRequest(
    string ChecklistItemKey,
    bool IsCompleted,
    string? ResponseValue = null,
    long? ExpectedVersion = null);

public sealed record AcknowledgeWorkOrderSafetyRequest(
    bool IsConfirmed,
    string? ExpectedSafetyHash = null);

public sealed record WorkOrderSafetyAcknowledgementResponse(
    Guid Id,
    Guid WorkOrderId,
    Guid TechnicianUserId,
    string SafetySnapshotHash,
    bool IsConfirmed,
    DateTime AcknowledgedAtUtc);

public sealed record WorkOrderSafetyStatusResponse(
    Guid WorkOrderId,
    bool RequiresAcknowledgement,
    string? SafetyGuidelines,
    string? SafetySnapshotHash,
    bool CurrentUserAcknowledged,
    IReadOnlyList<WorkOrderSafetyAcknowledgementResponse> Acknowledgements);

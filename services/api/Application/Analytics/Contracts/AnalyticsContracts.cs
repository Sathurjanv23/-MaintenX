namespace MaintenX.Api.Application.Analytics.Contracts;

using MaintenX.Api.Domain.WorkOrders;

public enum AnalyticsOperationErrorKind
{
    None = 0,
    Validation = 400,
    Unauthorized = 401,
    Forbidden = 403,
    NotFound = 404
}

public sealed record AnalyticsOperationResult<T>
{
    public bool IsSuccess { get; private init; }
    public T? Data { get; private init; }
    public AnalyticsOperationErrorKind ErrorKind { get; private init; }
    public string? ErrorCode { get; private init; }
    public string? ErrorMessage { get; private init; }

    public static AnalyticsOperationResult<T> Success(T data) => new()
    {
        IsSuccess = true,
        Data = data
    };

    public static AnalyticsOperationResult<T> Fail(
        AnalyticsOperationErrorKind kind,
        string code,
        string message) => new()
    {
        IsSuccess = false,
        ErrorKind = kind,
        ErrorCode = code,
        ErrorMessage = message
    };
}

public sealed record AnalyticsQueryFilter(
    DateTime FromUtc,
    DateTime ToUtc,
    Guid? SiteId = null,
    WorkOrderPriority? Priority = null,
    WorkOrderCategory? Category = null);

public sealed record ExecutiveOverviewResponse(
    DateTime FromUtc,
    DateTime ToUtc,
    DateTime AsOfUtc,
    int TotalWorkOrders,
    int OpenWorkOrders,
    int InProgressWorkOrders,
    int OnHoldWorkOrders,
    int CompletedOrClosedWorkOrders,
    int CancelledWorkOrders,
    int OverdueOpenWorkOrders,
    int PreventiveWorkOrders,
    int ReactiveWorkOrders,
    decimal? MeanTimeToResolutionHours,
    decimal? MeanFirstResponseHours,
    decimal? SlaCompliancePercent,
    decimal? PreventiveCompletionPercent,
    string CostDataSourceNotice);

public sealed record SlaPriorityBreakdownItem(
    WorkOrderPriority Priority,
    int EvaluatedCount,
    int MetCount,
    int BreachedCount,
    int OpenOverdueCount,
    decimal? CompliancePercent);

public sealed record SlaAnalyticsResponse(
    DateTime FromUtc,
    DateTime ToUtc,
    DateTime AsOfUtc,
    int TotalEvaluatedWithDueDate,
    int TotalMet,
    int TotalBreached,
    int TotalWithoutDueDate,
    decimal? OverallCompliancePercent,
    IReadOnlyList<SlaPriorityBreakdownItem> ByPriority);

public sealed record SiteCostSummaryItem(
    Guid SiteId,
    string SiteCode,
    string SiteName,
    int WorkOrderCount,
    int TotalLaborMinutes,
    decimal TotalLaborCost,
    decimal TotalPartsCost,
    decimal TotalRecordedCost);

public sealed record CostAnalyticsResponse(
    DateTime FromUtc,
    DateTime ToUtc,
    DateTime AsOfUtc,
    string CurrencyNotice,
    string CostDataSourceNotice,
    int TotalWorkOrders,
    int TotalLaborMinutes,
    decimal TotalLaborCost,
    decimal TotalPartsCost,
    decimal TotalRecordedCost,
    decimal PreventiveRecordedCost,
    decimal ReactiveRecordedCost,
    IReadOnlyList<SiteCostSummaryItem> BySite);

public sealed record TechnicianWorkloadItem(
    Guid TechnicianUserId,
    int AssignedActiveCount,
    int InProgressCount,
    int CompletedInRangeCount,
    int OverdueActiveCount,
    int TotalLaborMinutes);

public sealed record WorkloadAnalyticsResponse(
    DateTime FromUtc,
    DateTime ToUtc,
    DateTime AsOfUtc,
    int UnassignedActiveCount,
    IReadOnlyList<TechnicianWorkloadItem> Technicians);

public sealed record AssetRepeatFailureItem(
    Guid AssetId,
    string AssetTag,
    string AssetName,
    Guid SiteId,
    int ReactiveWorkOrderCount,
    int TotalWorkOrderCount,
    decimal TotalRecordedCost,
    DateTime LatestReportedAtUtc);

public sealed record AssetRepeatFailuresResponse(
    DateTime FromUtc,
    DateTime ToUtc,
    DateTime AsOfUtc,
    IReadOnlyList<AssetRepeatFailureItem> TopAssets);

public sealed record AnalyticsWorkOrderFact(
    Guid Id,
    string ReferenceNumber,
    string Title,
    Guid SiteId,
    string SiteCode,
    string SiteName,
    Guid? AssetId,
    string? AssetTag,
    string? AssetName,
    Guid? AssignedToUserId,
    WorkOrderCategory Category,
    WorkOrderPriority Priority,
    WorkOrderStatus Status,
    bool IsPreventive,
    DateTime ReportedAtUtc,
    DateTime? TriagedAtUtc,
    DateTime? AssignedAtUtc,
    DateTime? ActualStartedAtUtc,
    DateTime? ScheduledDueAtUtc,
    DateTime? CompletedAtUtc,
    DateTime? ClosedAtUtc,
    int LaborMinutes,
    decimal LaborCost,
    decimal PartsCost);

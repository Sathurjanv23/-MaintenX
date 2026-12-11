namespace MaintenX.Api.Application.Notifications.Contracts;

public static class NotificationEventTypes
{
    public const string WorkOrderAssigned = "WorkOrderAssigned";
    public const string WorkOrderReassigned = "WorkOrderReassigned";
    public const string WorkOrderStarted = "WorkOrderStarted";
    public const string WorkOrderOnHold = "WorkOrderOnHold";
    public const string WorkOrderResumed = "WorkOrderResumed";
    public const string WorkOrderResolutionSubmitted = "WorkOrderResolutionSubmitted";
    public const string WorkOrderVerifiedClosed = "WorkOrderVerifiedClosed";
    public const string WorkOrderReopened = "WorkOrderReopened";
    public const string WorkOrderCancelled = "WorkOrderCancelled";
    public const string PreventiveWorkOrderGenerated = "PreventiveWorkOrderGenerated";

    public static readonly IReadOnlyList<string> All =
    [
        WorkOrderAssigned,
        WorkOrderReassigned,
        WorkOrderStarted,
        WorkOrderOnHold,
        WorkOrderResumed,
        WorkOrderResolutionSubmitted,
        WorkOrderVerifiedClosed,
        WorkOrderReopened,
        WorkOrderCancelled,
        PreventiveWorkOrderGenerated
    ];
}

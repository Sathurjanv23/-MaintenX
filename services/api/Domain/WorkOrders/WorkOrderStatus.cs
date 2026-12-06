namespace MaintenX.Api.Domain.WorkOrders;

/// <summary>
/// Canonical lifecycle states for reactive maintenance work orders.
/// </summary>
public enum WorkOrderStatus
{
    Open = 1,
    Triaged = 2,
    Assigned = 3,
    InProgress = 4,
    OnHold = 5,
    PendingVerification = 6,
    Closed = 7,
    Reopened = 8,
    Cancelled = 9
}

namespace MaintenX.Api.Domain.WorkOrders;

/// <summary>
/// Priority levels for work order triage and SLA tracking (FR-013).
/// </summary>
public enum WorkOrderPriority
{
    Low = 1,
    Medium = 2,
    High = 3,
    Emergency = 4
}

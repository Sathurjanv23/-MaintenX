namespace MaintenX.Api.Domain.WorkOrders;

/// <summary>
/// Maintenance trade/work categories for reactive work orders (FR-012).
/// </summary>
public enum WorkOrderCategory
{
    Electrical = 1,
    Plumbing = 2,
    Hvac = 3,
    Mechanical = 4,
    Structural = 5,
    Safety = 6,
    Cleaning = 7,
    General = 8
}

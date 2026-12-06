namespace MaintenX.Api.Domain.Facilities;

/// <summary>
/// Lifecycle status for tenant-scoped facility spatial entities.
/// Hard deletion is prohibited to preserve historical maintenance and audit integrity.
/// </summary>
public enum FacilityLifecycleStatus
{
    Active = 1,
    Archived = 2
}

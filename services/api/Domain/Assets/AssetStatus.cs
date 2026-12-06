namespace MaintenX.Api.Domain.Assets;

/// <summary>
/// Canonical lifecycle states for tenant-scoped equipment assets.
/// Hard deletion is prohibited to preserve service, warranty, and audit history.
/// </summary>
public enum AssetStatus
{
    Operational = 1,
    UnderMaintenance = 2,
    OutOfService = 3,
    Retired = 4,
    Archived = 5
}

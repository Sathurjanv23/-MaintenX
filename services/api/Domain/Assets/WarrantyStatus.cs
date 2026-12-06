namespace MaintenX.Api.Domain.Assets;

/// <summary>
/// Deterministic warranty coverage status calculated against a UTC calendar date.
/// </summary>
public enum WarrantyStatus
{
    Unknown = 0,
    NotStarted = 1,
    Active = 2,
    ExpiringSoon = 3,
    Expired = 4
}

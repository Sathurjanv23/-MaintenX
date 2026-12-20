namespace MaintenX.Api.Domain.Vendors;

public enum VendorStatus
{
    Active = 1,
    Suspended = 2,
    Archived = 3
}

public enum VendorContactGrantStatus
{
    Active = 1,
    Revoked = 2
}

public enum VendorAssignmentStatus
{
    Assigned = 1,
    Acknowledged = 2,
    InProgress = 3,
    Completed = 4,
    Revoked = 5
}

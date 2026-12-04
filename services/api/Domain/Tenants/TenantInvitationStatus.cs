namespace MaintenX.Api.Domain.Tenants;

/// <summary>
/// Lifecycle status of a tenant membership invitation.
/// </summary>
public enum TenantInvitationStatus
{
    Pending = 1,
    Accepted = 2,
    Revoked = 3,
    Expired = 4
}

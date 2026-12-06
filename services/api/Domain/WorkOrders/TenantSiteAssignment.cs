namespace MaintenX.Api.Domain.WorkOrders;

using MaintenX.Api.Domain.Assets;
using MaintenX.Api.Domain.Tenants;

/// <summary>
/// Explicit site-level access assignment binding a tenant membership to an authorized site.
/// Supports deny-by-default site-scoped authorization for technicians and site-restricted roles.
/// </summary>
public sealed class TenantSiteAssignment : ITenantEntity
{
    public Guid Id { get; private set; }
    public Guid TenantId { get; private set; }
    public Guid MembershipId { get; private set; }
    public Guid SiteId { get; private set; }
    public Guid GrantedByUserId { get; private set; }
    public DateTime GrantedAtUtc { get; private set; }
    public DateTime? RevokedAtUtc { get; private set; }
    public long Version { get; private set; }

    public bool IsActive => !RevokedAtUtc.HasValue;

    public TenantSiteAssignment()
    {
    }

    public static TenantSiteAssignment Grant(
        Guid tenantId,
        Guid membershipId,
        Guid siteId,
        Guid grantedByUserId,
        DateTime utcNow)
    {
        if (tenantId == Guid.Empty) throw new ArgumentException("TenantId must not be empty.", nameof(tenantId));
        if (membershipId == Guid.Empty) throw new ArgumentException("MembershipId must not be empty.", nameof(membershipId));
        if (siteId == Guid.Empty) throw new ArgumentException("SiteId must not be empty.", nameof(siteId));
        if (grantedByUserId == Guid.Empty) throw new ArgumentException("GrantedByUserId must not be empty.", nameof(grantedByUserId));

        return new TenantSiteAssignment
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            MembershipId = membershipId,
            SiteId = siteId,
            GrantedByUserId = grantedByUserId,
            GrantedAtUtc = Asset.EnsureUtc(utcNow),
            RevokedAtUtc = null,
            Version = 1
        };
    }

    public bool Revoke(DateTime utcNow)
    {
        if (RevokedAtUtc.HasValue) return false;
        RevokedAtUtc = Asset.EnsureUtc(utcNow);
        Version++;
        return true;
    }
}

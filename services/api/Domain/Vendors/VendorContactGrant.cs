namespace MaintenX.Api.Domain.Vendors;

using MaintenX.Api.Domain.Assets;
using MaintenX.Api.Domain.Tenants;

public sealed class VendorContactGrant : ITenantEntity
{
    private VendorContactGrant()
    {
    }

    public Guid Id { get; private set; }
    public Guid TenantId { get; private set; }
    public Guid VendorOrganizationId { get; private set; }
    public Guid UserId { get; private set; }
    public Guid GrantedByUserId { get; private set; }
    public VendorContactGrantStatus Status { get; private set; } = VendorContactGrantStatus.Active;
    public DateTime GrantedAtUtc { get; private set; }
    public DateTime? ExpiresAtUtc { get; private set; }
    public DateTime? RevokedAtUtc { get; private set; }
    public long Version { get; private set; }

    public bool IsCurrentlyActive(DateTime utcNow)
    {
        if (Status != VendorContactGrantStatus.Active || RevokedAtUtc.HasValue) return false;
        if (ExpiresAtUtc.HasValue && Asset.EnsureUtc(utcNow) >= ExpiresAtUtc.Value) return false;
        return true;
    }

    public static VendorContactGrant Create(
        Guid tenantId,
        Guid vendorOrganizationId,
        Guid userId,
        Guid grantedByUserId,
        DateTime? expiresAtUtc,
        DateTime utcNow)
    {
        if (tenantId == Guid.Empty) throw new ArgumentException("TenantId is required.", nameof(tenantId));
        if (vendorOrganizationId == Guid.Empty) throw new ArgumentException("VendorOrganizationId is required.", nameof(vendorOrganizationId));
        if (userId == Guid.Empty) throw new ArgumentException("UserId is required.", nameof(userId));
        if (grantedByUserId == Guid.Empty) throw new ArgumentException("GrantedByUserId is required.", nameof(grantedByUserId));

        var now = Asset.EnsureUtc(utcNow);
        DateTime? exp = expiresAtUtc.HasValue ? Asset.EnsureUtc(expiresAtUtc.Value) : null;
        if (exp.HasValue && exp.Value <= now)
        {
            throw new ArgumentException("ExpiresAtUtc must be in the future.", nameof(expiresAtUtc));
        }

        return new VendorContactGrant
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            VendorOrganizationId = vendorOrganizationId,
            UserId = userId,
            GrantedByUserId = grantedByUserId,
            Status = VendorContactGrantStatus.Active,
            GrantedAtUtc = now,
            ExpiresAtUtc = exp,
            Version = 1
        };
    }

    public void Revoke(DateTime utcNow)
    {
        if (Status == VendorContactGrantStatus.Revoked) return;
        Status = VendorContactGrantStatus.Revoked;
        RevokedAtUtc = Asset.EnsureUtc(utcNow);
        Version++;
    }
}

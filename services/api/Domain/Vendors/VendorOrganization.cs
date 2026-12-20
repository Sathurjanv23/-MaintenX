namespace MaintenX.Api.Domain.Vendors;

using MaintenX.Api.Domain.Assets;
using MaintenX.Api.Domain.Facilities;
using MaintenX.Api.Domain.Tenants;

public sealed class VendorOrganization : ITenantEntity
{
    public const int MaxCodeLength = 40;
    public const int MaxNameLength = 160;
    public const int MaxTradeLength = 120;
    public const int MaxEmailLength = 256;

    private VendorOrganization()
    {
    }

    public Guid Id { get; private set; }
    public Guid TenantId { get; private set; }
    public string Code { get; private set; } = string.Empty;
    public string Name { get; private set; } = string.Empty;
    public string TradeSpecialty { get; private set; } = string.Empty;
    public string ContactEmail { get; private set; } = string.Empty;
    public VendorStatus Status { get; private set; } = VendorStatus.Active;
    public DateTime CreatedAtUtc { get; private set; }
    public DateTime UpdatedAtUtc { get; private set; }
    public long Version { get; private set; }

    public static string NormalizeCode(string code)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(code, nameof(code));
        var normalized = code.Trim().ToUpperInvariant();
        if (normalized.Length > MaxCodeLength)
        {
            throw new ArgumentException($"Vendor code cannot exceed {MaxCodeLength} characters.", nameof(code));
        }

        return normalized;
    }

    public static string NormalizeEmail(string email)
    {
        var normalized = Site.ValidateRequiredText(email, MaxEmailLength, nameof(email)).ToLowerInvariant();
        if (!normalized.Contains('@') || !normalized.Contains('.'))
        {
            throw new ArgumentException("ContactEmail must be a valid email address.", nameof(email));
        }

        return normalized;
    }

    public static VendorOrganization Create(
        Guid tenantId,
        string code,
        string name,
        string tradeSpecialty,
        string contactEmail,
        DateTime utcNow)
    {
        if (tenantId == Guid.Empty) throw new ArgumentException("TenantId is required.", nameof(tenantId));
        var now = Asset.EnsureUtc(utcNow);

        return new VendorOrganization
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            Code = NormalizeCode(code),
            Name = Site.ValidateRequiredText(name, MaxNameLength, nameof(name)),
            TradeSpecialty = Site.ValidateRequiredText(tradeSpecialty, MaxTradeLength, nameof(tradeSpecialty)),
            ContactEmail = NormalizeEmail(contactEmail),
            Status = VendorStatus.Active,
            CreatedAtUtc = now,
            UpdatedAtUtc = now,
            Version = 1
        };
    }

    public void Suspend(DateTime utcNow)
    {
        if (Status == VendorStatus.Archived) throw new InvalidOperationException("Cannot suspend an archived vendor.");
        Status = VendorStatus.Suspended;
        UpdatedAtUtc = Asset.EnsureUtc(utcNow);
        Version++;
    }

    public void Archive(DateTime utcNow)
    {
        if (Status == VendorStatus.Archived) return;
        Status = VendorStatus.Archived;
        UpdatedAtUtc = Asset.EnsureUtc(utcNow);
        Version++;
    }
}

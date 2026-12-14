namespace MaintenX.Api.Domain.Inventory;

using System.Text.RegularExpressions;
using MaintenX.Api.Domain.Tenants;

public sealed class InventoryStore : ITenantEntity
{
    public const int MaxCodeLength = 32;
    public const int MaxNameLength = 150;

    private static readonly Regex CodePattern = new(
        @"^[A-Z0-9][A-Z0-9\-_]{0,31}$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private InventoryStore()
    {
    }

    public Guid Id { get; private set; }
    public Guid TenantId { get; private set; }
    public Guid SiteId { get; private set; }
    public string Code { get; private set; } = string.Empty;
    public string Name { get; private set; } = string.Empty;
    public string? Description { get; private set; }
    public InventoryStoreStatus Status { get; private set; } = InventoryStoreStatus.Active;
    public DateTime CreatedAtUtc { get; private set; }
    public DateTime UpdatedAtUtc { get; private set; }
    public long Version { get; private set; }

    public static InventoryStore Create(
        Guid tenantId,
        Guid siteId,
        string code,
        string name,
        string? description,
        DateTime utcNow)
    {
        if (tenantId == Guid.Empty) throw new ArgumentException("TenantId is required.", nameof(tenantId));
        if (siteId == Guid.Empty) throw new ArgumentException("SiteId is required.", nameof(siteId));
        if (string.IsNullOrWhiteSpace(code)) throw new ArgumentException("Store code is required.", nameof(code));
        if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("Store name is required.", nameof(name));

        var normalizedCode = code.Trim().ToUpperInvariant();
        if (!CodePattern.IsMatch(normalizedCode))
        {
            throw new ArgumentException("Store code must be alphanumeric with '-' or '_' (max 32 chars).", nameof(code));
        }

        var trimmedName = name.Trim();
        if (trimmedName.Length > MaxNameLength) throw new ArgumentException($"Store name cannot exceed {MaxNameLength} characters.", nameof(name));

        return new InventoryStore
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            SiteId = siteId,
            Code = normalizedCode,
            Name = trimmedName,
            Description = string.IsNullOrWhiteSpace(description) ? null : description.Trim(),
            Status = InventoryStoreStatus.Active,
            CreatedAtUtc = utcNow,
            UpdatedAtUtc = utcNow,
            Version = 1
        };
    }

    public void Archive(DateTime utcNow)
    {
        if (Status == InventoryStoreStatus.Archived) return;
        Status = InventoryStoreStatus.Archived;
        UpdatedAtUtc = utcNow;
        Version++;
    }

    public void Restore(DateTime utcNow)
    {
        if (Status == InventoryStoreStatus.Active) return;
        Status = InventoryStoreStatus.Active;
        UpdatedAtUtc = utcNow;
        Version++;
    }
}

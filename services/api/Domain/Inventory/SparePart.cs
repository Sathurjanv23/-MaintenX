namespace MaintenX.Api.Domain.Inventory;

using System.Text.RegularExpressions;
using MaintenX.Api.Domain.Tenants;

public sealed class SparePart : ITenantEntity
{
    public const int MaxSkuLength = 48;
    public const int MaxNameLength = 150;
    public const int MaxDescriptionLength = 1000;
    public const int MaxUnitLength = 24;

    private static readonly Regex SkuPattern = new(
        @"^[A-Z0-9][A-Z0-9\-_\.]{0,47}$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private SparePart()
    {
    }

    public Guid Id { get; private set; }
    public Guid TenantId { get; private set; }
    public string Sku { get; private set; } = string.Empty;
    public string Name { get; private set; } = string.Empty;
    public string? Description { get; private set; }
    public string UnitOfMeasure { get; private set; } = "EA";
    public decimal UnitCost { get; private set; }
    public decimal ReorderPoint { get; private set; }
    public SparePartStatus Status { get; private set; } = SparePartStatus.Active;
    public DateTime CreatedAtUtc { get; private set; }
    public DateTime UpdatedAtUtc { get; private set; }
    public long Version { get; private set; }

    public static string NormalizeSku(string sku)
    {
        if (string.IsNullOrWhiteSpace(sku))
        {
            throw new ArgumentException("SKU is required.", nameof(sku));
        }

        var normalized = sku.Trim().ToUpperInvariant();
        if (!SkuPattern.IsMatch(normalized))
        {
            throw new ArgumentException("SKU must start with alphanumeric and use A-Z, 0-9, '-', '_', or '.' (max 48 chars).", nameof(sku));
        }

        return normalized;
    }

    public static SparePart Create(
        Guid tenantId,
        string sku,
        string name,
        string? description,
        string unitOfMeasure,
        decimal unitCost,
        decimal reorderPoint,
        DateTime utcNow)
    {
        if (tenantId == Guid.Empty) throw new ArgumentException("TenantId is required.", nameof(tenantId));
        if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("Part name is required.", nameof(name));
        if (string.IsNullOrWhiteSpace(unitOfMeasure)) throw new ArgumentException("Unit of measure is required.", nameof(unitOfMeasure));
        if (unitCost < 0m) throw new ArgumentOutOfRangeException(nameof(unitCost), "Unit cost cannot be negative.");
        if (reorderPoint < 0m) throw new ArgumentOutOfRangeException(nameof(reorderPoint), "Reorder point cannot be negative.");

        var trimmedName = name.Trim();
        if (trimmedName.Length > MaxNameLength) throw new ArgumentException($"Part name cannot exceed {MaxNameLength} characters.", nameof(name));
        var trimmedUnit = unitOfMeasure.Trim().ToUpperInvariant();
        if (trimmedUnit.Length > MaxUnitLength) throw new ArgumentException($"Unit cannot exceed {MaxUnitLength} characters.", nameof(unitOfMeasure));
        var trimmedDesc = string.IsNullOrWhiteSpace(description) ? null : description.Trim();
        if (trimmedDesc?.Length > MaxDescriptionLength) throw new ArgumentException($"Description cannot exceed {MaxDescriptionLength} characters.", nameof(description));

        return new SparePart
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            Sku = NormalizeSku(sku),
            Name = trimmedName,
            Description = trimmedDesc,
            UnitOfMeasure = trimmedUnit,
            UnitCost = decimal.Round(unitCost, 4, MidpointRounding.AwayFromZero),
            ReorderPoint = decimal.Round(reorderPoint, 4, MidpointRounding.AwayFromZero),
            Status = SparePartStatus.Active,
            CreatedAtUtc = utcNow,
            UpdatedAtUtc = utcNow,
            Version = 1
        };
    }

    public void Update(string name, string? description, decimal unitCost, decimal reorderPoint, DateTime utcNow)
    {
        if (Status == SparePartStatus.Archived)
        {
            throw new InvalidOperationException("Cannot update an archived spare part.");
        }
        if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("Part name is required.", nameof(name));
        if (unitCost < 0m) throw new ArgumentOutOfRangeException(nameof(unitCost), "Unit cost cannot be negative.");
        if (reorderPoint < 0m) throw new ArgumentOutOfRangeException(nameof(reorderPoint), "Reorder point cannot be negative.");

        var trimmedName = name.Trim();
        if (trimmedName.Length > MaxNameLength) throw new ArgumentException($"Part name cannot exceed {MaxNameLength} characters.", nameof(name));

        Name = trimmedName;
        Description = string.IsNullOrWhiteSpace(description) ? null : description.Trim();
        UnitCost = decimal.Round(unitCost, 4, MidpointRounding.AwayFromZero);
        ReorderPoint = decimal.Round(reorderPoint, 4, MidpointRounding.AwayFromZero);
        UpdatedAtUtc = utcNow;
        Version++;
    }

    public void Archive(DateTime utcNow)
    {
        if (Status == SparePartStatus.Archived) return;
        Status = SparePartStatus.Archived;
        UpdatedAtUtc = utcNow;
        Version++;
    }

    public void Restore(DateTime utcNow)
    {
        if (Status == SparePartStatus.Active) return;
        Status = SparePartStatus.Active;
        UpdatedAtUtc = utcNow;
        Version++;
    }
}

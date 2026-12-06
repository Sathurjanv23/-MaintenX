namespace MaintenX.Api.Domain.Assets;

using MaintenX.Api.Domain.Facilities;
using MaintenX.Api.Domain.Tenants;

/// <summary>
/// Tenant-scoped equipment asset category aggregate.
/// </summary>
public sealed class AssetCategory : ITenantEntity
{
    public const int MaxCodeLength = Site.MaxCodeLength;
    public const int MaxNameLength = 150;
    public const int MaxDescriptionLength = 1000;

    public Guid Id { get; private set; }
    public Guid TenantId { get; private set; }
    public string Code { get; private set; } = string.Empty;
    public string Name { get; private set; } = string.Empty;
    public string? Description { get; private set; }
    public AssetCategoryStatus Status { get; private set; } = AssetCategoryStatus.Active;
    public DateTime? ArchivedAtUtc { get; private set; }
    public DateTime CreatedAtUtc { get; private set; }
    public DateTime UpdatedAtUtc { get; private set; }
    public long Version { get; private set; }

    public AssetCategory()
    {
    }

    public static AssetCategory Create(
        Guid tenantId,
        string code,
        string name,
        string? description,
        DateTime utcNow)
    {
        if (tenantId == Guid.Empty)
        {
            throw new ArgumentException("TenantId must not be empty.", nameof(tenantId));
        }

        var normalizedCode = Site.NormalizeAndValidateCode(code, nameof(code));
        var normalizedName = Site.NormalizeRequiredText(name, MaxNameLength, nameof(name));
        var normalizedDescription = Site.NormalizeOptionalText(description, MaxDescriptionLength, nameof(description));
        var timestamp = Site.EnsureUtc(utcNow, nameof(utcNow));

        return new AssetCategory
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            Code = normalizedCode,
            Name = normalizedName,
            Description = normalizedDescription,
            Status = AssetCategoryStatus.Active,
            ArchivedAtUtc = null,
            CreatedAtUtc = timestamp,
            UpdatedAtUtc = timestamp,
            Version = 1
        };
    }

    public bool UpdateMetadata(
        string name,
        string? description,
        DateTime utcNow)
    {
        if (Status == AssetCategoryStatus.Archived)
        {
            throw new InvalidOperationException("Archived asset categories cannot be modified until restored.");
        }

        var normalizedName = Site.NormalizeRequiredText(name, MaxNameLength, nameof(name));
        var normalizedDescription = Site.NormalizeOptionalText(description, MaxDescriptionLength, nameof(description));
        var timestamp = Site.EnsureUtc(utcNow, nameof(utcNow));

        if (string.Equals(Name, normalizedName, StringComparison.Ordinal) &&
            string.Equals(Description, normalizedDescription, StringComparison.Ordinal))
        {
            return false;
        }

        Name = normalizedName;
        Description = normalizedDescription;
        UpdatedAtUtc = timestamp;
        Version++;
        return true;
    }

    public void Archive(DateTime utcNow)
    {
        if (Status == AssetCategoryStatus.Archived)
        {
            throw new InvalidOperationException("Asset category is already archived.");
        }

        var timestamp = Site.EnsureUtc(utcNow, nameof(utcNow));
        Status = AssetCategoryStatus.Archived;
        ArchivedAtUtc = timestamp;
        UpdatedAtUtc = timestamp;
        Version++;
    }

    public void Restore(DateTime utcNow)
    {
        if (Status != AssetCategoryStatus.Archived)
        {
            throw new InvalidOperationException("Only archived asset categories can be restored.");
        }

        var timestamp = Site.EnsureUtc(utcNow, nameof(utcNow));
        Status = AssetCategoryStatus.Active;
        ArchivedAtUtc = null;
        UpdatedAtUtc = timestamp;
        Version++;
    }
}

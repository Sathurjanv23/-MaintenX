namespace MaintenX.Api.Domain.Assets;

using System.Text.RegularExpressions;
using MaintenX.Api.Domain.Facilities;
using MaintenX.Api.Domain.Tenants;

/// <summary>
/// Tenant-scoped equipment asset aggregate anchored to an authorized facility location.
/// </summary>
public sealed class Asset : ITenantEntity
{
    public const int MaxAssetTagLength = 64;
    public const int MaxNameLength = 150;
    public const int MaxDescriptionLength = 2000;
    public const int MaxManufacturerLength = 120;
    public const int MaxModelNumberLength = 120;
    public const int MaxSerialNumberLength = 120;
    public const int MaxWarrantyProviderLength = 150;
    public const int MaxWarrantyNotesLength = 1000;

    private static readonly Regex AssetTagPattern = new(
        @"^[A-Z0-9][A-Z0-9\-_]{0,63}$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public Guid Id { get; private set; }
    public Guid TenantId { get; private set; }
    public Guid CategoryId { get; private set; }
    public string AssetTag { get; private set; } = string.Empty;
    public string Name { get; private set; } = string.Empty;
    public string? Description { get; private set; }
    public string? Manufacturer { get; private set; }
    public string? ModelNumber { get; private set; }
    public string? SerialNumber { get; private set; }

    public Guid SiteId { get; private set; }
    public Guid? BuildingId { get; private set; }
    public Guid? FloorId { get; private set; }
    public Guid? FacilityUnitId { get; private set; }

    public DateOnly? PurchaseDate { get; private set; }
    public DateOnly? InstallationDate { get; private set; }
    public DateOnly? WarrantyStartDate { get; private set; }
    public DateOnly? WarrantyEndDate { get; private set; }
    public string? WarrantyProvider { get; private set; }
    public string? WarrantyNotes { get; private set; }

    public AssetStatus Status { get; private set; } = AssetStatus.Operational;
    public DateTime? ArchivedAtUtc { get; private set; }
    public DateTime CreatedAtUtc { get; private set; }
    public DateTime UpdatedAtUtc { get; private set; }
    public long Version { get; private set; }

    public Asset()
    {
    }

    public static DateTime EnsureUtc(DateTime value) => value.Kind == DateTimeKind.Utc ? value : DateTime.SpecifyKind(value.ToUniversalTime(), DateTimeKind.Utc);

    public static string NormalizeAndValidateAssetTag(string assetTag, string paramName = "assetTag")
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(assetTag, paramName);
        var normalized = assetTag.Trim().ToUpperInvariant();
        if (normalized.Length > MaxAssetTagLength || !AssetTagPattern.IsMatch(normalized))
        {
            throw new ArgumentException(
                $"AssetTag '{normalized}' must be 1-{MaxAssetTagLength} uppercase alphanumeric characters, hyphens, or underscores, starting with alphanumeric.",
                paramName);
        }

        return normalized;
    }

    public static void ValidateLocationHierarchy(
        Guid siteId,
        Guid? buildingId,
        Guid? floorId,
        Guid? facilityUnitId)
    {
        if (siteId == Guid.Empty)
        {
            throw new ArgumentException("SiteId must not be empty.", nameof(siteId));
        }

        if (buildingId.HasValue && buildingId.Value == Guid.Empty)
        {
            throw new ArgumentException("BuildingId must not be empty when specified.", nameof(buildingId));
        }

        if (floorId.HasValue && floorId.Value == Guid.Empty)
        {
            throw new ArgumentException("FloorId must not be empty when specified.", nameof(floorId));
        }

        if (facilityUnitId.HasValue && facilityUnitId.Value == Guid.Empty)
        {
            throw new ArgumentException("FacilityUnitId must not be empty when specified.", nameof(facilityUnitId));
        }

        if (floorId.HasValue && !buildingId.HasValue)
        {
            throw new ArgumentException("BuildingId is required when FloorId is specified.", nameof(buildingId));
        }

        if (facilityUnitId.HasValue && (!floorId.HasValue || !buildingId.HasValue))
        {
            throw new ArgumentException("BuildingId and FloorId are required when FacilityUnitId is specified.", nameof(facilityUnitId));
        }
    }

    public static void ValidateDates(
        DateOnly? purchaseDate,
        DateOnly? installationDate,
        DateOnly? warrantyStartDate,
        DateOnly? warrantyEndDate)
    {
        if (purchaseDate.HasValue && installationDate.HasValue && installationDate.Value < purchaseDate.Value)
        {
            throw new ArgumentException("InstallationDate cannot be earlier than PurchaseDate.", nameof(installationDate));
        }

        if (warrantyStartDate.HasValue && warrantyEndDate.HasValue && warrantyEndDate.Value < warrantyStartDate.Value)
        {
            throw new ArgumentException("WarrantyEndDate cannot be earlier than WarrantyStartDate.", nameof(warrantyEndDate));
        }
    }

    public static Asset Create(
        Guid tenantId,
        Guid categoryId,
        string assetTag,
        string name,
        string? description,
        string? manufacturer,
        string? modelNumber,
        string? serialNumber,
        Guid siteId,
        Guid? buildingId,
        Guid? floorId,
        Guid? facilityUnitId,
        DateOnly? purchaseDate,
        DateOnly? installationDate,
        DateOnly? warrantyStartDate,
        DateOnly? warrantyEndDate,
        string? warrantyProvider,
        string? warrantyNotes,
        AssetStatus initialStatus,
        DateTime utcNow)
    {
        if (tenantId == Guid.Empty)
        {
            throw new ArgumentException("TenantId must not be empty.", nameof(tenantId));
        }

        if (categoryId == Guid.Empty)
        {
            throw new ArgumentException("CategoryId must not be empty.", nameof(categoryId));
        }

        if (initialStatus == AssetStatus.Archived || initialStatus == AssetStatus.Retired)
        {
            throw new ArgumentException("New assets cannot be created in Retired or Archived status.", nameof(initialStatus));
        }

        if (!Enum.IsDefined(initialStatus))
        {
            throw new ArgumentException("Invalid initial asset status.", nameof(initialStatus));
        }

        ValidateLocationHierarchy(siteId, buildingId, floorId, facilityUnitId);
        ValidateDates(purchaseDate, installationDate, warrantyStartDate, warrantyEndDate);

        var normalizedTag = NormalizeAndValidateAssetTag(assetTag, nameof(assetTag));
        var normalizedName = Site.ValidateRequiredText(name, MaxNameLength, nameof(name));
        var normalizedDescription = Site.ValidateOptionalText(description, MaxDescriptionLength, nameof(description));
        var normalizedManufacturer = Site.ValidateOptionalText(manufacturer, MaxManufacturerLength, nameof(manufacturer));
        var normalizedModelNumber = Site.ValidateOptionalText(modelNumber, MaxModelNumberLength, nameof(modelNumber));
        var normalizedSerialNumber = Site.ValidateOptionalText(serialNumber, MaxSerialNumberLength, nameof(serialNumber));
        var normalizedWarrantyProvider = Site.ValidateOptionalText(warrantyProvider, MaxWarrantyProviderLength, nameof(warrantyProvider));
        var normalizedWarrantyNotes = Site.ValidateOptionalText(warrantyNotes, MaxWarrantyNotesLength, nameof(warrantyNotes));
        var timestamp = EnsureUtc(utcNow);

        return new Asset
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            CategoryId = categoryId,
            AssetTag = normalizedTag,
            Name = normalizedName,
            Description = normalizedDescription,
            Manufacturer = normalizedManufacturer,
            ModelNumber = normalizedModelNumber,
            SerialNumber = normalizedSerialNumber,
            SiteId = siteId,
            BuildingId = buildingId,
            FloorId = floorId,
            FacilityUnitId = facilityUnitId,
            PurchaseDate = purchaseDate,
            InstallationDate = installationDate,
            WarrantyStartDate = warrantyStartDate,
            WarrantyEndDate = warrantyEndDate,
            WarrantyProvider = normalizedWarrantyProvider,
            WarrantyNotes = normalizedWarrantyNotes,
            Status = initialStatus,
            ArchivedAtUtc = null,
            CreatedAtUtc = timestamp,
            UpdatedAtUtc = timestamp,
            Version = 1
        };
    }

    public bool UpdateMetadata(
        Guid categoryId,
        string name,
        string? description,
        string? manufacturer,
        string? modelNumber,
        string? serialNumber,
        DateOnly? purchaseDate,
        DateOnly? installationDate,
        DateOnly? warrantyStartDate,
        DateOnly? warrantyEndDate,
        string? warrantyProvider,
        string? warrantyNotes,
        DateTime utcNow)
    {
        if (Status == AssetStatus.Archived)
        {
            throw new InvalidOperationException("Archived assets cannot be modified until restored.");
        }

        if (categoryId == Guid.Empty)
        {
            throw new ArgumentException("CategoryId must not be empty.", nameof(categoryId));
        }

        ValidateDates(purchaseDate, installationDate, warrantyStartDate, warrantyEndDate);

        var normalizedName = Site.ValidateRequiredText(name, MaxNameLength, nameof(name));
        var normalizedDescription = Site.ValidateOptionalText(description, MaxDescriptionLength, nameof(description));
        var normalizedManufacturer = Site.ValidateOptionalText(manufacturer, MaxManufacturerLength, nameof(manufacturer));
        var normalizedModelNumber = Site.ValidateOptionalText(modelNumber, MaxModelNumberLength, nameof(modelNumber));
        var normalizedSerialNumber = Site.ValidateOptionalText(serialNumber, MaxSerialNumberLength, nameof(serialNumber));
        var normalizedWarrantyProvider = Site.ValidateOptionalText(warrantyProvider, MaxWarrantyProviderLength, nameof(warrantyProvider));
        var normalizedWarrantyNotes = Site.ValidateOptionalText(warrantyNotes, MaxWarrantyNotesLength, nameof(warrantyNotes));
        var timestamp = EnsureUtc(utcNow);

        if (CategoryId == categoryId &&
            string.Equals(Name, normalizedName, StringComparison.Ordinal) &&
            string.Equals(Description, normalizedDescription, StringComparison.Ordinal) &&
            string.Equals(Manufacturer, normalizedManufacturer, StringComparison.Ordinal) &&
            string.Equals(ModelNumber, normalizedModelNumber, StringComparison.Ordinal) &&
            string.Equals(SerialNumber, normalizedSerialNumber, StringComparison.Ordinal) &&
            PurchaseDate == purchaseDate &&
            InstallationDate == installationDate &&
            WarrantyStartDate == warrantyStartDate &&
            WarrantyEndDate == warrantyEndDate &&
            string.Equals(WarrantyProvider, normalizedWarrantyProvider, StringComparison.Ordinal) &&
            string.Equals(WarrantyNotes, normalizedWarrantyNotes, StringComparison.Ordinal))
        {
            return false;
        }

        CategoryId = categoryId;
        Name = normalizedName;
        Description = normalizedDescription;
        Manufacturer = normalizedManufacturer;
        ModelNumber = normalizedModelNumber;
        SerialNumber = normalizedSerialNumber;
        PurchaseDate = purchaseDate;
        InstallationDate = installationDate;
        WarrantyStartDate = warrantyStartDate;
        WarrantyEndDate = warrantyEndDate;
        WarrantyProvider = normalizedWarrantyProvider;
        WarrantyNotes = normalizedWarrantyNotes;
        UpdatedAtUtc = timestamp;
        Version++;
        return true;
    }

    public bool ChangeStatus(AssetStatus targetStatus, DateTime utcNow)
    {
        if (!Enum.IsDefined(targetStatus))
        {
            throw new ArgumentException("Invalid asset status.", nameof(targetStatus));
        }

        if (Status == AssetStatus.Archived)
        {
            throw new InvalidOperationException("Archived assets cannot transition status; restore the asset first.");
        }

        if (targetStatus == AssetStatus.Archived)
        {
            throw new InvalidOperationException("Use Archive() to archive an asset.");
        }

        if (Status == targetStatus)
        {
            return false;
        }

        if (Status == AssetStatus.Retired && targetStatus == AssetStatus.Operational)
        {
            throw new InvalidOperationException("Retired assets cannot transition directly to Operational; transition to OutOfService for inspection first.");
        }

        var timestamp = EnsureUtc(utcNow);
        Status = targetStatus;
        UpdatedAtUtc = timestamp;
        Version++;
        return true;
    }

    public bool MoveLocation(
        Guid siteId,
        Guid? buildingId,
        Guid? floorId,
        Guid? facilityUnitId,
        DateTime utcNow)
    {
        if (Status == AssetStatus.Archived)
        {
            throw new InvalidOperationException("Archived assets cannot be moved until restored.");
        }

        ValidateLocationHierarchy(siteId, buildingId, floorId, facilityUnitId);
        var timestamp = EnsureUtc(utcNow);

        if (SiteId == siteId &&
            BuildingId == buildingId &&
            FloorId == floorId &&
            FacilityUnitId == facilityUnitId)
        {
            return false;
        }

        SiteId = siteId;
        BuildingId = buildingId;
        FloorId = floorId;
        FacilityUnitId = facilityUnitId;
        UpdatedAtUtc = timestamp;
        Version++;
        return true;
    }

    public void Archive(DateTime utcNow)
    {
        if (Status == AssetStatus.Archived)
        {
            throw new InvalidOperationException("Asset is already archived.");
        }

        var timestamp = EnsureUtc(utcNow);
        Status = AssetStatus.Archived;
        ArchivedAtUtc = timestamp;
        UpdatedAtUtc = timestamp;
        Version++;
    }

    public void Restore(DateTime utcNow)
    {
        if (Status != AssetStatus.Archived)
        {
            throw new InvalidOperationException("Only archived assets can be restored.");
        }

        var timestamp = EnsureUtc(utcNow);
        Status = AssetStatus.OutOfService;
        ArchivedAtUtc = null;
        UpdatedAtUtc = timestamp;
        Version++;
    }

    public WarrantyStatus GetWarrantyStatus(DateOnly todayUtc, int expiringSoonDays = 30)
    {
        if (!WarrantyEndDate.HasValue)
        {
            return WarrantyStatus.Unknown;
        }

        if (WarrantyStartDate.HasValue && todayUtc < WarrantyStartDate.Value)
        {
            return WarrantyStatus.NotStarted;
        }

        if (todayUtc > WarrantyEndDate.Value)
        {
            return WarrantyStatus.Expired;
        }

        var daysRemaining = WarrantyEndDate.Value.DayNumber - todayUtc.DayNumber;
        return daysRemaining <= expiringSoonDays ? WarrantyStatus.ExpiringSoon : WarrantyStatus.Active;
    }
}

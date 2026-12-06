namespace MaintenX.Api.Domain.Facilities;

using MaintenX.Api.Domain.Tenants;

/// <summary>
/// Tenant-owned floor within a <see cref="Building"/>.
/// Supports negative basement numbers (e.g. -3), ground floor (0), and upper floors.
/// </summary>
public sealed class Floor : ITenantEntity
{
    public const int MinFloorNumber = -20;
    public const int MaxFloorNumber = 200;

    public Guid Id { get; private set; }
    public Guid TenantId { get; private set; }
    public Guid SiteId { get; private set; }
    public Guid BuildingId { get; private set; }
    public int FloorNumber { get; private set; }
    public string Code { get; private set; } = string.Empty;
    public string Name { get; private set; } = string.Empty;
    public string? Description { get; private set; }
    public FacilityLifecycleStatus Status { get; private set; } = FacilityLifecycleStatus.Active;
    public DateTime? ArchivedAtUtc { get; private set; }
    public DateTime CreatedAtUtc { get; private set; }
    public DateTime UpdatedAtUtc { get; private set; }
    public long Version { get; private set; }

    public Floor()
    {
    }

    public static int ValidateFloorNumber(int floorNumber)
    {
        if (floorNumber < MinFloorNumber || floorNumber > MaxFloorNumber)
        {
            throw new ArgumentOutOfRangeException(
                nameof(floorNumber),
                floorNumber,
                $"Floor number must be between {MinFloorNumber} and {MaxFloorNumber}.");
        }

        return floorNumber;
    }

    public static Floor Create(
        Building parentBuilding,
        int floorNumber,
        string code,
        string name,
        string? description = null,
        DateTime? utcNow = null)
    {
        ArgumentNullException.ThrowIfNull(parentBuilding);
        if (parentBuilding.Status != FacilityLifecycleStatus.Active)
        {
            throw new InvalidOperationException($"Cannot create a floor under archived building '{parentBuilding.Id}'.");
        }

        var now = utcNow ?? DateTime.UtcNow;
        return new Floor
        {
            Id = Guid.NewGuid(),
            TenantId = parentBuilding.TenantId,
            SiteId = parentBuilding.SiteId,
            BuildingId = parentBuilding.Id,
            FloorNumber = ValidateFloorNumber(floorNumber),
            Code = Site.NormalizeAndValidateCode(code, nameof(code)),
            Name = Site.ValidateRequiredText(name, Site.MaxNameLength, nameof(name)),
            Description = Site.ValidateOptionalText(description, Site.MaxDescriptionLength, nameof(description)),
            Status = FacilityLifecycleStatus.Active,
            ArchivedAtUtc = null,
            CreatedAtUtc = now,
            UpdatedAtUtc = now,
            Version = 1
        };
    }

    public bool UpdateMetadata(int floorNumber, string name, string? description, DateTime utcNow)
    {
        if (Status != FacilityLifecycleStatus.Active)
        {
            throw new InvalidOperationException($"Archived floor '{Id}' cannot be modified until restored.");
        }

        var nextFloorNumber = ValidateFloorNumber(floorNumber);
        var nextName = Site.ValidateRequiredText(name, Site.MaxNameLength, nameof(name));
        var nextDesc = Site.ValidateOptionalText(description, Site.MaxDescriptionLength, nameof(description));

        if (FloorNumber == nextFloorNumber && Name == nextName && Description == nextDesc)
        {
            return false;
        }

        FloorNumber = nextFloorNumber;
        Name = nextName;
        Description = nextDesc;
        UpdatedAtUtc = utcNow;
        Version++;
        return true;
    }

    public bool Archive(DateTime utcNow)
    {
        if (Status == FacilityLifecycleStatus.Archived)
        {
            return false;
        }

        Status = FacilityLifecycleStatus.Archived;
        ArchivedAtUtc = utcNow;
        UpdatedAtUtc = utcNow;
        Version++;
        return true;
    }

    public bool Restore(Building parentBuilding, DateTime utcNow)
    {
        ArgumentNullException.ThrowIfNull(parentBuilding);
        if (parentBuilding.TenantId != TenantId || parentBuilding.Id != BuildingId)
        {
            throw new InvalidOperationException("Parent building mismatch.");
        }

        if (parentBuilding.Status != FacilityLifecycleStatus.Active)
        {
            throw new InvalidOperationException($"Cannot restore floor '{Id}' while parent building '{BuildingId}' is archived.");
        }

        if (Status == FacilityLifecycleStatus.Active)
        {
            return false;
        }

        Status = FacilityLifecycleStatus.Active;
        ArchivedAtUtc = null;
        UpdatedAtUtc = utcNow;
        Version++;
        return true;
    }
}

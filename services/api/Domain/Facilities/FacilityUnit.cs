namespace MaintenX.Api.Domain.Facilities;

using MaintenX.Api.Domain.Tenants;

/// <summary>
/// Leaf spatial entity (unit, room, suite, or zone) within a <see cref="Floor"/>.
/// </summary>
public sealed class FacilityUnit : ITenantEntity
{
    public const int MaxUnitTypeLength = 50;

    public Guid Id { get; private set; }
    public Guid TenantId { get; private set; }
    public Guid SiteId { get; private set; }
    public Guid BuildingId { get; private set; }
    public Guid FloorId { get; private set; }
    public string Code { get; private set; } = string.Empty;
    public string Name { get; private set; } = string.Empty;
    public string UnitType { get; private set; } = "Room";
    public string? Description { get; private set; }
    public FacilityLifecycleStatus Status { get; private set; } = FacilityLifecycleStatus.Active;
    public DateTime? ArchivedAtUtc { get; private set; }
    public DateTime CreatedAtUtc { get; private set; }
    public DateTime UpdatedAtUtc { get; private set; }
    public long Version { get; private set; }

    public FacilityUnit()
    {
    }

    public static FacilityUnit Create(
        Floor parentFloor,
        string code,
        string name,
        string? unitType = null,
        string? description = null,
        DateTime? utcNow = null)
    {
        ArgumentNullException.ThrowIfNull(parentFloor);
        if (parentFloor.Status != FacilityLifecycleStatus.Active)
        {
            throw new InvalidOperationException($"Cannot create a unit under archived floor '{parentFloor.Id}'.");
        }

        var now = utcNow ?? DateTime.UtcNow;
        var effectiveType = string.IsNullOrWhiteSpace(unitType)
            ? "Room"
            : Site.ValidateRequiredText(unitType, MaxUnitTypeLength, nameof(unitType));

        return new FacilityUnit
        {
            Id = Guid.NewGuid(),
            TenantId = parentFloor.TenantId,
            SiteId = parentFloor.SiteId,
            BuildingId = parentFloor.BuildingId,
            FloorId = parentFloor.Id,
            Code = Site.NormalizeAndValidateCode(code, nameof(code)),
            Name = Site.ValidateRequiredText(name, Site.MaxNameLength, nameof(name)),
            UnitType = effectiveType,
            Description = Site.ValidateOptionalText(description, Site.MaxDescriptionLength, nameof(description)),
            Status = FacilityLifecycleStatus.Active,
            ArchivedAtUtc = null,
            CreatedAtUtc = now,
            UpdatedAtUtc = now,
            Version = 1
        };
    }

    public bool UpdateMetadata(string name, string? unitType, string? description, DateTime utcNow)
    {
        if (Status != FacilityLifecycleStatus.Active)
        {
            throw new InvalidOperationException($"Archived unit '{Id}' cannot be modified until restored.");
        }

        var nextName = Site.ValidateRequiredText(name, Site.MaxNameLength, nameof(name));
        var nextType = string.IsNullOrWhiteSpace(unitType)
            ? UnitType
            : Site.ValidateRequiredText(unitType, MaxUnitTypeLength, nameof(unitType));
        var nextDesc = Site.ValidateOptionalText(description, Site.MaxDescriptionLength, nameof(description));

        if (Name == nextName && UnitType == nextType && Description == nextDesc)
        {
            return false;
        }

        Name = nextName;
        UnitType = nextType;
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

    public bool Restore(Floor parentFloor, DateTime utcNow)
    {
        ArgumentNullException.ThrowIfNull(parentFloor);
        if (parentFloor.TenantId != TenantId || parentFloor.Id != FloorId)
        {
            throw new InvalidOperationException("Parent floor mismatch.");
        }

        if (parentFloor.Status != FacilityLifecycleStatus.Active)
        {
            throw new InvalidOperationException($"Cannot restore unit '{Id}' while parent floor '{FloorId}' is archived.");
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

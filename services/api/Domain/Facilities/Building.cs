namespace MaintenX.Api.Domain.Facilities;

using MaintenX.Api.Domain.Tenants;

/// <summary>
/// Tenant-owned building belonging to a parent <see cref="Site"/>.
/// </summary>
public sealed class Building : ITenantEntity
{
    public Guid Id { get; private set; }
    public Guid TenantId { get; private set; }
    public Guid SiteId { get; private set; }
    public string Code { get; private set; } = string.Empty;
    public string Name { get; private set; } = string.Empty;
    public string? Description { get; private set; }
    public FacilityLifecycleStatus Status { get; private set; } = FacilityLifecycleStatus.Active;
    public DateTime? ArchivedAtUtc { get; private set; }
    public DateTime CreatedAtUtc { get; private set; }
    public DateTime UpdatedAtUtc { get; private set; }
    public long Version { get; private set; }

    public Building()
    {
    }

    public static Building Create(
        Site parentSite,
        string code,
        string name,
        string? description = null,
        DateTime? utcNow = null)
    {
        ArgumentNullException.ThrowIfNull(parentSite);
        if (parentSite.Status != FacilityLifecycleStatus.Active)
        {
            throw new InvalidOperationException($"Cannot create a building under archived site '{parentSite.Id}'.");
        }

        var now = utcNow ?? DateTime.UtcNow;
        return new Building
        {
            Id = Guid.NewGuid(),
            TenantId = parentSite.TenantId,
            SiteId = parentSite.Id,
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

    public bool UpdateMetadata(string name, string? description, DateTime utcNow)
    {
        if (Status != FacilityLifecycleStatus.Active)
        {
            throw new InvalidOperationException($"Archived building '{Id}' cannot be modified until restored.");
        }

        var nextName = Site.ValidateRequiredText(name, Site.MaxNameLength, nameof(name));
        var nextDesc = Site.ValidateOptionalText(description, Site.MaxDescriptionLength, nameof(description));

        if (Name == nextName && Description == nextDesc)
        {
            return false;
        }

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

    public bool Restore(Site parentSite, DateTime utcNow)
    {
        ArgumentNullException.ThrowIfNull(parentSite);
        if (parentSite.TenantId != TenantId || parentSite.Id != SiteId)
        {
            throw new InvalidOperationException("Parent site mismatch.");
        }

        if (parentSite.Status != FacilityLifecycleStatus.Active)
        {
            throw new InvalidOperationException($"Cannot restore building '{Id}' while parent site '{SiteId}' is archived.");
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

namespace MaintenX.Api.Domain.MaintenanceSchedules;

using MaintenX.Api.Domain.Assets;
using MaintenX.Api.Domain.Tenants;

/// <summary>
/// Tenant-scoped technician team that can be assigned as the default owner of generated preventive maintenance work orders.
/// </summary>
public sealed class TechnicianTeam : ITenantEntity
{
    public const int MaxNameLength = 150;
    public const int MaxDescriptionLength = 1000;

    private readonly List<TechnicianTeamMember> _members = [];

    public Guid Id { get; private set; }
    public Guid TenantId { get; private set; }
    public Guid? SiteId { get; private set; }
    public string Name { get; private set; } = string.Empty;
    public string? Description { get; private set; }
    public TechnicianTeamStatus Status { get; private set; } = TechnicianTeamStatus.Active;
    public DateTime CreatedAtUtc { get; private set; }
    public DateTime UpdatedAtUtc { get; private set; }
    public long Version { get; private set; }

    public IReadOnlyCollection<TechnicianTeamMember> Members => _members;

    public TechnicianTeam()
    {
    }

    public static TechnicianTeam Create(
        Guid tenantId,
        string name,
        string? description,
        Guid? siteId,
        DateTime utcNow)
    {
        if (tenantId == Guid.Empty) throw new ArgumentException("TenantId is required.", nameof(tenantId));
        if (siteId.HasValue && siteId.Value == Guid.Empty) throw new ArgumentException("SiteId cannot be empty.", nameof(siteId));
        var now = MaintenanceDomainHelpers.EnsureUtc(utcNow, nameof(utcNow));

        return new TechnicianTeam
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            SiteId = siteId,
            Name = MaintenanceDomainHelpers.NormalizeRequiredText(name, MaxNameLength, nameof(name)),
            Description = MaintenanceDomainHelpers.NormalizeOptionalText(description, MaxDescriptionLength, nameof(description)),
            Status = TechnicianTeamStatus.Active,
            CreatedAtUtc = now,
            UpdatedAtUtc = now,
            Version = 1
        };
    }

    public void Update(string name, string? description, Guid? siteId, DateTime utcNow)
    {
        if (Status == TechnicianTeamStatus.Archived)
            throw new InvalidOperationException("Cannot update an archived technician team.");
        if (siteId.HasValue && siteId.Value == Guid.Empty)
            throw new ArgumentException("SiteId cannot be empty.", nameof(siteId));

        var now = MaintenanceDomainHelpers.EnsureUtc(utcNow, nameof(utcNow));
        Name = MaintenanceDomainHelpers.NormalizeRequiredText(name, MaxNameLength, nameof(name));
        Description = MaintenanceDomainHelpers.NormalizeOptionalText(description, MaxDescriptionLength, nameof(description));
        SiteId = siteId;
        UpdatedAtUtc = now;
        Version++;
    }

    public bool Archive(DateTime utcNow)
    {
        if (Status == TechnicianTeamStatus.Archived) return false;
        Status = TechnicianTeamStatus.Archived;
        UpdatedAtUtc = MaintenanceDomainHelpers.EnsureUtc(utcNow, nameof(utcNow));
        Version++;
        return true;
    }

    public bool Restore(DateTime utcNow)
    {
        if (Status == TechnicianTeamStatus.Active) return false;
        Status = TechnicianTeamStatus.Active;
        UpdatedAtUtc = MaintenanceDomainHelpers.EnsureUtc(utcNow, nameof(utcNow));
        Version++;
        return true;
    }
}

public sealed class TechnicianTeamMember : ITenantEntity
{
    public Guid Id { get; private set; }
    public Guid TenantId { get; private set; }
    public Guid TeamId { get; private set; }
    public Guid MembershipId { get; private set; }
    public Guid UserId { get; private set; }
    public bool IsLead { get; private set; }
    public bool IsActive { get; private set; } = true;
    public DateTime AddedAtUtc { get; private set; }
    public DateTime? RemovedAtUtc { get; private set; }

    public TechnicianTeamMember()
    {
    }

    public static TechnicianTeamMember Add(
        Guid tenantId,
        Guid teamId,
        Guid membershipId,
        Guid userId,
        bool isLead,
        DateTime utcNow)
    {
        if (tenantId == Guid.Empty) throw new ArgumentException("TenantId is required.", nameof(tenantId));
        if (teamId == Guid.Empty) throw new ArgumentException("TeamId is required.", nameof(teamId));
        if (membershipId == Guid.Empty) throw new ArgumentException("MembershipId is required.", nameof(membershipId));
        if (userId == Guid.Empty) throw new ArgumentException("UserId is required.", nameof(userId));

        return new TechnicianTeamMember
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            TeamId = teamId,
            MembershipId = membershipId,
            UserId = userId,
            IsLead = isLead,
            IsActive = true,
            AddedAtUtc = MaintenanceDomainHelpers.EnsureUtc(utcNow, nameof(utcNow))
        };
    }

    public void Remove(DateTime utcNow)
    {
        if (!IsActive) return;
        IsActive = false;
        RemovedAtUtc = MaintenanceDomainHelpers.EnsureUtc(utcNow, nameof(utcNow));
    }
}

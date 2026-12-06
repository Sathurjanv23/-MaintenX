namespace MaintenX.Api.Domain.MaintenanceSchedules;

using MaintenX.Api.Domain.Assets;
using MaintenX.Api.Domain.Tenants;

/// <summary>
/// Individual step within a preventive maintenance checklist.
/// </summary>
public sealed class MaintenanceChecklistItem : ITenantEntity
{
    public const int MaxTitleLength = 200;
    public const int MaxInstructionsLength = 1000;

    public Guid Id { get; private set; }
    public Guid TenantId { get; private set; }
    public Guid ChecklistId { get; private set; }
    public int SortOrder { get; private set; }
    public string Title { get; private set; } = string.Empty;
    public string? Instructions { get; private set; }
    public bool IsRequired { get; private set; }

    public MaintenanceChecklistItem()
    {
    }

    internal MaintenanceChecklistItem(
        Guid id,
        Guid tenantId,
        Guid checklistId,
        int sortOrder,
        string title,
        string? instructions,
        bool isRequired)
    {
        Id = id;
        TenantId = tenantId;
        ChecklistId = checklistId;
        SortOrder = sortOrder;
        Title = title;
        Instructions = instructions;
        IsRequired = isRequired;
    }

    public static MaintenanceChecklistItem Create(
        Guid tenantId,
        Guid checklistId,
        int sortOrder,
        string title,
        string? instructions = null,
        bool isRequired = true)
    {
        if (tenantId == Guid.Empty) throw new ArgumentException("TenantId is required.", nameof(tenantId));
        if (checklistId == Guid.Empty) throw new ArgumentException("ChecklistId is required.", nameof(checklistId));
        if (sortOrder < 1) throw new ArgumentOutOfRangeException(nameof(sortOrder), "SortOrder must be at least 1.");

        return new MaintenanceChecklistItem(
            Guid.NewGuid(),
            tenantId,
            checklistId,
            sortOrder,
            MaintenanceDomainHelpers.NormalizeRequiredText(title, MaxTitleLength, nameof(title)),
            MaintenanceDomainHelpers.NormalizeOptionalText(instructions, MaxInstructionsLength, nameof(instructions)),
            isRequired);
    }
}

/// <summary>
/// Reusable tenant-scoped preventive maintenance checklist template.
/// </summary>
public sealed class MaintenanceChecklist : ITenantEntity
{
    public const int MaxNameLength = 150;
    public const int MaxDescriptionLength = 2000;
    public const int MaxSafetyGuidelinesLength = 4000;

    private readonly List<MaintenanceChecklistItem> _items = [];

    public Guid Id { get; private set; }
    public Guid TenantId { get; private set; }
    public string Name { get; private set; } = string.Empty;
    public string? Description { get; private set; }
    public string? SafetyGuidelines { get; private set; }
    public bool IsArchived { get; private set; }
    public DateTime? ArchivedAtUtc { get; private set; }
    public DateTime CreatedAtUtc { get; private set; }
    public DateTime UpdatedAtUtc { get; private set; }
    public long Version { get; private set; }

    public IReadOnlyCollection<MaintenanceChecklistItem> Items => _items;

    public MaintenanceChecklist()
    {
    }

    public static MaintenanceChecklist Create(
        Guid tenantId,
        string name,
        string? description,
        string? safetyGuidelines,
        IEnumerable<(string Title, string? Instructions, bool IsRequired)>? items,
        DateTime utcNow)
    {
        if (tenantId == Guid.Empty) throw new ArgumentException("TenantId is required.", nameof(tenantId));
        var now = MaintenanceDomainHelpers.EnsureUtc(utcNow, nameof(utcNow));

        var checklist = new MaintenanceChecklist
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            Name = MaintenanceDomainHelpers.NormalizeRequiredText(name, MaxNameLength, nameof(name)),
            Description = MaintenanceDomainHelpers.NormalizeOptionalText(description, MaxDescriptionLength, nameof(description)),
            SafetyGuidelines = MaintenanceDomainHelpers.NormalizeOptionalText(safetyGuidelines, MaxSafetyGuidelinesLength, nameof(safetyGuidelines)),
            IsArchived = false,
            CreatedAtUtc = now,
            UpdatedAtUtc = now,
            Version = 1
        };

        if (items is not null)
        {
            checklist.SetItemsInternal(items);
        }

        return checklist;
    }

    public void Update(
        string name,
        string? description,
        string? safetyGuidelines,
        IEnumerable<(string Title, string? Instructions, bool IsRequired)>? items,
        DateTime utcNow)
    {
        if (IsArchived) throw new InvalidOperationException("Cannot update an archived checklist.");
        var now = MaintenanceDomainHelpers.EnsureUtc(utcNow, nameof(utcNow));

        Name = MaintenanceDomainHelpers.NormalizeRequiredText(name, MaxNameLength, nameof(name));
        Description = MaintenanceDomainHelpers.NormalizeOptionalText(description, MaxDescriptionLength, nameof(description));
        SafetyGuidelines = MaintenanceDomainHelpers.NormalizeOptionalText(safetyGuidelines, MaxSafetyGuidelinesLength, nameof(safetyGuidelines));
        if (items is not null)
        {
            SetItemsInternal(items);
        }

        UpdatedAtUtc = now;
        Version++;
    }

    public bool Archive(DateTime utcNow)
    {
        if (IsArchived) return false;
        var now = MaintenanceDomainHelpers.EnsureUtc(utcNow, nameof(utcNow));
        IsArchived = true;
        ArchivedAtUtc = now;
        UpdatedAtUtc = now;
        Version++;
        return true;
    }

    public bool Restore(DateTime utcNow)
    {
        if (!IsArchived) return false;
        var now = MaintenanceDomainHelpers.EnsureUtc(utcNow, nameof(utcNow));
        IsArchived = false;
        ArchivedAtUtc = null;
        UpdatedAtUtc = now;
        Version++;
        return true;
    }

    private void SetItemsInternal(IEnumerable<(string Title, string? Instructions, bool IsRequired)> items)
    {
        _items.Clear();
        var order = 1;
        foreach (var (title, instructions, isRequired) in items)
        {
            _items.Add(MaintenanceChecklistItem.Create(TenantId, Id, order++, title, instructions, isRequired));
        }
    }
}

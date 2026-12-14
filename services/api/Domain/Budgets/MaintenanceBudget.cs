namespace MaintenX.Api.Domain.Budgets;

using System.Text.RegularExpressions;
using MaintenX.Api.Domain.Assets;
using MaintenX.Api.Domain.Facilities;
using MaintenX.Api.Domain.Tenants;
using MaintenX.Api.Domain.WorkOrders;

public sealed partial class MaintenanceBudget : ITenantEntity
{
    public const int MaxCodeLength = 40;
    public const int MaxNameLength = 160;
    public const int MaxCostCenterLength = 64;
    public const int MaxNotesLength = 1000;

    private static readonly Regex CurrencyPattern = MyCurrencyRegex();

    private MaintenanceBudget()
    {
    }

    public Guid Id { get; private set; }
    public Guid TenantId { get; private set; }
    public string Code { get; private set; } = string.Empty;
    public string Name { get; private set; } = string.Empty;
    public Guid? SiteId { get; private set; }
    public WorkOrderCategory? Category { get; private set; }
    public string? CostCenter { get; private set; }
    public BudgetPeriodType PeriodType { get; private set; }
    public DateTime PeriodStartUtc { get; private set; }
    public DateTime PeriodEndUtc { get; private set; }
    public string CurrencyCode { get; private set; } = "USD";
    public decimal TargetAmount { get; private set; }
    public BudgetStatus Status { get; private set; } = BudgetStatus.Draft;
    public Guid OwnerUserId { get; private set; }
    public string? Notes { get; private set; }
    public Guid? ApprovedByUserId { get; private set; }
    public DateTime? ApprovedAtUtc { get; private set; }
    public DateTime CreatedAtUtc { get; private set; }
    public DateTime UpdatedAtUtc { get; private set; }
    public long Version { get; private set; }

    public static string NormalizeCode(string code)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(code, nameof(code));
        var normalized = code.Trim().ToUpperInvariant();
        if (normalized.Length > MaxCodeLength)
        {
            throw new ArgumentException($"Budget code cannot exceed {MaxCodeLength} characters.", nameof(code));
        }

        return normalized;
    }

    public static string NormalizeCurrencyCode(string currencyCode)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(currencyCode, nameof(currencyCode));
        var normalized = currencyCode.Trim().ToUpperInvariant();
        if (!CurrencyPattern.IsMatch(normalized))
        {
            throw new ArgumentException("CurrencyCode must be a 3-letter ISO-4217 code (e.g. USD).", nameof(currencyCode));
        }

        return normalized;
    }

    public static (DateTime StartUtc, DateTime EndUtc) ValidatePeriod(DateTime startUtc, DateTime endUtc)
    {
        var s = Asset.EnsureUtc(startUtc);
        var e = Asset.EnsureUtc(endUtc);
        if (e <= s)
        {
            throw new ArgumentException("PeriodEndUtc must be strictly later than PeriodStartUtc.", nameof(endUtc));
        }

        return (s, e);
    }

    public static decimal ValidateTargetAmount(decimal amount)
    {
        if (amount < 0m)
        {
            throw new ArgumentOutOfRangeException(nameof(amount), "TargetAmount cannot be negative.");
        }

        return decimal.Round(amount, 4, MidpointRounding.AwayFromZero);
    }

    public static MaintenanceBudget Create(
        Guid tenantId,
        string code,
        string name,
        Guid? siteId,
        WorkOrderCategory? category,
        string? costCenter,
        BudgetPeriodType periodType,
        DateTime periodStartUtc,
        DateTime periodEndUtc,
        string currencyCode,
        decimal targetAmount,
        Guid ownerUserId,
        string? notes,
        DateTime utcNow)
    {
        if (tenantId == Guid.Empty) throw new ArgumentException("TenantId is required.", nameof(tenantId));
        if (ownerUserId == Guid.Empty) throw new ArgumentException("OwnerUserId is required.", nameof(ownerUserId));
        if (siteId.HasValue && siteId.Value == Guid.Empty) throw new ArgumentException("SiteId cannot be empty.", nameof(siteId));
        if (category.HasValue && !Enum.IsDefined(category.Value)) throw new ArgumentException("Invalid WorkOrderCategory.", nameof(category));
        if (!Enum.IsDefined(periodType)) throw new ArgumentException("Invalid BudgetPeriodType.", nameof(periodType));

        var (start, end) = ValidatePeriod(periodStartUtc, periodEndUtc);
        var now = Asset.EnsureUtc(utcNow);

        return new MaintenanceBudget
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            Code = NormalizeCode(code),
            Name = Site.ValidateRequiredText(name, MaxNameLength, nameof(name)),
            SiteId = siteId,
            Category = category,
            CostCenter = Site.ValidateOptionalText(costCenter, MaxCostCenterLength, nameof(costCenter)),
            PeriodType = periodType,
            PeriodStartUtc = start,
            PeriodEndUtc = end,
            CurrencyCode = NormalizeCurrencyCode(currencyCode),
            TargetAmount = ValidateTargetAmount(targetAmount),
            Status = BudgetStatus.Draft,
            OwnerUserId = ownerUserId,
            Notes = Site.ValidateOptionalText(notes, MaxNotesLength, nameof(notes)),
            CreatedAtUtc = now,
            UpdatedAtUtc = now,
            Version = 1
        };
    }

    public MaintenanceBudgetRevision UpdateTarget(
        decimal newTargetAmount,
        string? name,
        string? notes,
        string reason,
        Guid actorUserId,
        DateTime utcNow)
    {
        if (actorUserId == Guid.Empty) throw new ArgumentException("ActorUserId is required.", nameof(actorUserId));
        if (Status is BudgetStatus.Closed or BudgetStatus.Archived)
        {
            throw new InvalidOperationException($"Cannot update budget in status '{Status}'.");
        }

        var prevTarget = TargetAmount;
        var prevStatus = Status;
        var now = Asset.EnsureUtc(utcNow);

        TargetAmount = ValidateTargetAmount(newTargetAmount);
        if (!string.IsNullOrWhiteSpace(name))
        {
            Name = Site.ValidateRequiredText(name, MaxNameLength, nameof(name));
        }

        if (notes is not null)
        {
            Notes = Site.ValidateOptionalText(notes, MaxNotesLength, nameof(notes));
        }

        UpdatedAtUtc = now;
        Version++;

        return MaintenanceBudgetRevision.Record(
            TenantId,
            Id,
            Version,
            prevTarget,
            TargetAmount,
            prevStatus,
            Status,
            reason,
            actorUserId,
            now);
    }

    public MaintenanceBudgetRevision Activate(Guid approverUserId, string reason, DateTime utcNow)
    {
        if (approverUserId == Guid.Empty) throw new ArgumentException("ApproverUserId is required.", nameof(approverUserId));
        if (Status != BudgetStatus.Draft)
        {
            throw new InvalidOperationException($"Only Draft budgets can be activated (current: '{Status}').");
        }

        var prevStatus = Status;
        var now = Asset.EnsureUtc(utcNow);

        Status = BudgetStatus.Active;
        ApprovedByUserId = approverUserId;
        ApprovedAtUtc = now;
        UpdatedAtUtc = now;
        Version++;

        return MaintenanceBudgetRevision.Record(
            TenantId,
            Id,
            Version,
            TargetAmount,
            TargetAmount,
            prevStatus,
            Status,
            reason,
            approverUserId,
            now);
    }

    public MaintenanceBudgetRevision Close(Guid actorUserId, string reason, DateTime utcNow)
    {
        if (actorUserId == Guid.Empty) throw new ArgumentException("ActorUserId is required.", nameof(actorUserId));
        if (Status != BudgetStatus.Active)
        {
            throw new InvalidOperationException($"Only Active budgets can be closed (current: '{Status}').");
        }

        var prevStatus = Status;
        var now = Asset.EnsureUtc(utcNow);

        Status = BudgetStatus.Closed;
        UpdatedAtUtc = now;
        Version++;

        return MaintenanceBudgetRevision.Record(
            TenantId,
            Id,
            Version,
            TargetAmount,
            TargetAmount,
            prevStatus,
            Status,
            reason,
            actorUserId,
            now);
    }

    public MaintenanceBudgetRevision Archive(Guid actorUserId, string reason, DateTime utcNow)
    {
        if (actorUserId == Guid.Empty) throw new ArgumentException("ActorUserId is required.", nameof(actorUserId));
        if (Status == BudgetStatus.Archived)
        {
            throw new InvalidOperationException("Budget is already archived.");
        }

        var prevStatus = Status;
        var now = Asset.EnsureUtc(utcNow);

        Status = BudgetStatus.Archived;
        UpdatedAtUtc = now;
        Version++;

        return MaintenanceBudgetRevision.Record(
            TenantId,
            Id,
            Version,
            TargetAmount,
            TargetAmount,
            prevStatus,
            Status,
            reason,
            actorUserId,
            now);
    }

    [GeneratedRegex("^[A-Z]{3}$")]
    private static partial Regex MyCurrencyRegex();
}

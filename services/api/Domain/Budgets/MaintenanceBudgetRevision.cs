namespace MaintenX.Api.Domain.Budgets;

using MaintenX.Api.Domain.Assets;
using MaintenX.Api.Domain.Facilities;
using MaintenX.Api.Domain.Tenants;

public sealed class MaintenanceBudgetRevision : ITenantEntity
{
    public const int MaxReasonLength = 500;

    private MaintenanceBudgetRevision()
    {
    }

    public Guid Id { get; private set; }
    public Guid TenantId { get; private set; }
    public Guid BudgetId { get; private set; }
    public long BudgetVersion { get; private set; }
    public decimal PreviousTargetAmount { get; private set; }
    public decimal NewTargetAmount { get; private set; }
    public BudgetStatus PreviousStatus { get; private set; }
    public BudgetStatus NewStatus { get; private set; }
    public string Reason { get; private set; } = string.Empty;
    public Guid ActorUserId { get; private set; }
    public DateTime CreatedAtUtc { get; private set; }

    public static MaintenanceBudgetRevision Record(
        Guid tenantId,
        Guid budgetId,
        long budgetVersion,
        decimal previousTargetAmount,
        decimal newTargetAmount,
        BudgetStatus previousStatus,
        BudgetStatus newStatus,
        string reason,
        Guid actorUserId,
        DateTime utcNow)
    {
        if (tenantId == Guid.Empty) throw new ArgumentException("TenantId is required.", nameof(tenantId));
        if (budgetId == Guid.Empty) throw new ArgumentException("BudgetId is required.", nameof(budgetId));
        if (actorUserId == Guid.Empty) throw new ArgumentException("ActorUserId is required.", nameof(actorUserId));

        return new MaintenanceBudgetRevision
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            BudgetId = budgetId,
            BudgetVersion = budgetVersion,
            PreviousTargetAmount = decimal.Round(previousTargetAmount, 4, MidpointRounding.AwayFromZero),
            NewTargetAmount = decimal.Round(newTargetAmount, 4, MidpointRounding.AwayFromZero),
            PreviousStatus = previousStatus,
            NewStatus = newStatus,
            Reason = Site.ValidateRequiredText(reason, MaxReasonLength, nameof(reason)),
            ActorUserId = actorUserId,
            CreatedAtUtc = Asset.EnsureUtc(utcNow)
        };
    }
}

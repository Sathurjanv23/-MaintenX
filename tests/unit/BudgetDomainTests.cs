namespace MaintenX.UnitTests;

using MaintenX.Api.Domain.Budgets;
using MaintenX.Api.Domain.WorkOrders;
using Xunit;

public sealed class BudgetDomainTests
{
    private static readonly DateTime Now = new(2026, 12, 14, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Create_NormalizesFields_And_TransitionsLifecycleWithAuditRevisions()
    {
        var tenantId = Guid.NewGuid();
        var siteId = Guid.NewGuid();
        var ownerId = Guid.NewGuid();
        var approverId = Guid.NewGuid();

        var budget = MaintenanceBudget.Create(
            tenantId,
            "  fy26-q4-hvac ",
            "Q4 HVAC Maintenance",
            siteId,
            WorkOrderCategory.Hvac,
            "CC-400",
            BudgetPeriodType.Quarterly,
            new DateTime(2026, 10, 1, 0, 0, 0, DateTimeKind.Utc),
            new DateTime(2027, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            "usd",
            25000.12345m,
            ownerId,
            "Initial draft",
            Now);

        Assert.Equal("FY26-Q4-HVAC", budget.Code);
        Assert.Equal("USD", budget.CurrencyCode);
        Assert.Equal(25000.1235m, budget.TargetAmount);
        Assert.Equal(BudgetStatus.Draft, budget.Status);
        Assert.Equal(1, budget.Version);

        var revAct = budget.Activate(approverId, "Approved by finance", Now.AddMinutes(5));
        Assert.Equal(BudgetStatus.Active, budget.Status);
        Assert.Equal(approverId, budget.ApprovedByUserId);
        Assert.Equal(2, budget.Version);
        Assert.Equal(BudgetStatus.Draft, revAct.PreviousStatus);
        Assert.Equal(BudgetStatus.Active, revAct.NewStatus);

        var revUpd = budget.UpdateTarget(30000m, null, "Mid-quarter top-up", "Emergency chiller repair", approverId, Now.AddMinutes(10));
        Assert.Equal(30000m, budget.TargetAmount);
        Assert.Equal(25000.1235m, revUpd.PreviousTargetAmount);
        Assert.Equal(30000m, revUpd.NewTargetAmount);
        Assert.Equal(3, budget.Version);

        var revClose = budget.Close(approverId, "Quarter ended", Now.AddDays(20));
        Assert.Equal(BudgetStatus.Closed, budget.Status);
        Assert.Equal(BudgetStatus.Closed, revClose.NewStatus);

        Assert.Throws<InvalidOperationException>(() =>
            budget.UpdateTarget(31000m, null, null, "Too late", approverId, Now.AddDays(21)));
    }

    [Fact]
    public void Create_RejectsInvalidPeriodCurrencyAndNegativeTarget()
    {
        var tenantId = Guid.NewGuid();
        var ownerId = Guid.NewGuid();

        Assert.Throws<ArgumentException>(() => MaintenanceBudget.Create(
            tenantId, "B1", "Bad Period", null, null, null, BudgetPeriodType.Monthly,
            Now, Now, "USD", 1000m, ownerId, null, Now));

        Assert.Throws<ArgumentException>(() => MaintenanceBudget.Create(
            tenantId, "B2", "Bad Currency", null, null, null, BudgetPeriodType.Monthly,
            Now, Now.AddDays(30), "US", 1000m, ownerId, null, Now));

        Assert.Throws<ArgumentOutOfRangeException>(() => MaintenanceBudget.Create(
            tenantId, "B3", "Negative Target", null, null, null, BudgetPeriodType.Monthly,
            Now, Now.AddDays(30), "USD", -1m, ownerId, null, Now));
    }

    [Fact]
    public void VarianceCalculator_HandlesZeroTargetAndOverBudgetSafely()
    {
        var zero = BudgetVarianceCalculator.Compute(0m, 450m, 100m);
        Assert.Null(zero.UtilizationPercent);
        Assert.Equal(BudgetVarianceDirection.ZeroTarget, zero.Direction);
        Assert.Equal(450m, zero.VarianceAmount);

        var over = BudgetVarianceCalculator.Compute(1000m, 1250m, 200m);
        Assert.Equal(125.00m, over.UtilizationPercent);
        Assert.Equal(BudgetVarianceDirection.OverBudget, over.Direction);
        Assert.Equal(250m, over.VarianceAmount);
        Assert.Equal(-250m, over.RemainingAgainstActual);
        Assert.Equal(-450m, over.RemainingIncludingCommitted);

        var under = BudgetVarianceCalculator.Compute(1000m, 400m, 150m);
        Assert.Equal(40.00m, under.UtilizationPercent);
        Assert.Equal(BudgetVarianceDirection.UnderBudget, under.Direction);
        Assert.Equal(600m, under.RemainingAgainstActual);
        Assert.Equal(450m, under.RemainingIncludingCommitted);
    }
}

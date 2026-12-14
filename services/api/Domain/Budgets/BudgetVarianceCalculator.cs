namespace MaintenX.Api.Domain.Budgets;

public sealed record BudgetVarianceMetrics(
    decimal TargetAmount,
    decimal ActualAmount,
    decimal CommittedAmount,
    decimal TotalActualPlusCommitted,
    decimal RemainingAgainstActual,
    decimal RemainingIncludingCommitted,
    decimal VarianceAmount,
    decimal? UtilizationPercent,
    BudgetVarianceDirection Direction);

public static class BudgetVarianceCalculator
{
    public static BudgetVarianceMetrics Compute(
        decimal targetAmount,
        decimal actualAmount,
        decimal committedAmount)
    {
        var target = decimal.Round(targetAmount, 4, MidpointRounding.AwayFromZero);
        var actual = decimal.Round(actualAmount, 4, MidpointRounding.AwayFromZero);
        var committed = decimal.Round(committedAmount, 4, MidpointRounding.AwayFromZero);
        var combined = decimal.Round(actual + committed, 4, MidpointRounding.AwayFromZero);
        var remainingActual = decimal.Round(target - actual, 4, MidpointRounding.AwayFromZero);
        var remainingCommitted = decimal.Round(target - combined, 4, MidpointRounding.AwayFromZero);
        var variance = decimal.Round(actual - target, 4, MidpointRounding.AwayFromZero);

        if (target <= 0m)
        {
            return new BudgetVarianceMetrics(
                target,
                actual,
                committed,
                combined,
                remainingActual,
                remainingCommitted,
                variance,
                null,
                BudgetVarianceDirection.ZeroTarget);
        }

        var utilization = decimal.Round((actual / target) * 100m, 2, MidpointRounding.AwayFromZero);
        var direction = actual > target
            ? BudgetVarianceDirection.OverBudget
            : actual == target
                ? BudgetVarianceDirection.OnTarget
                : BudgetVarianceDirection.UnderBudget;

        return new BudgetVarianceMetrics(
            target,
            actual,
            committed,
            combined,
            remainingActual,
            remainingCommitted,
            variance,
            utilization,
            direction);
    }
}

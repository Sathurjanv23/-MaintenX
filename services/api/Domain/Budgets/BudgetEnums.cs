namespace MaintenX.Api.Domain.Budgets;

public enum BudgetPeriodType
{
    Monthly = 1,
    Quarterly = 2,
    Annual = 3,
    Custom = 4
}

public enum BudgetStatus
{
    Draft = 1,
    Active = 2,
    Closed = 3,
    Archived = 4
}

public enum BudgetVarianceDirection
{
    UnderBudget = 1,
    OnTarget = 2,
    OverBudget = 3,
    ZeroTarget = 4
}

namespace MaintenX.Api.Application.Budgets.Contracts;

using MaintenX.Api.Domain.Budgets;
using MaintenX.Api.Domain.WorkOrders;

public enum BudgetOperationErrorKind
{
    None = 0,
    Validation = 400,
    Unauthorized = 401,
    Forbidden = 403,
    NotFound = 404,
    Conflict = 409
}

public sealed record BudgetOperationResult<T>
{
    public bool IsSuccess { get; private init; }
    public T? Data { get; private init; }
    public BudgetOperationErrorKind ErrorKind { get; private init; }
    public string? ErrorCode { get; private init; }
    public string? ErrorMessage { get; private init; }

    public static BudgetOperationResult<T> Success(T data) => new()
    {
        IsSuccess = true,
        Data = data
    };

    public static BudgetOperationResult<T> Fail(
        BudgetOperationErrorKind kind,
        string code,
        string message) => new()
    {
        IsSuccess = false,
        ErrorKind = kind,
        ErrorCode = code,
        ErrorMessage = message
    };
}

public sealed record CreateBudgetRequest(
    string Code,
    string Name,
    Guid? SiteId,
    WorkOrderCategory? Category,
    string? CostCenter,
    BudgetPeriodType PeriodType,
    DateTime PeriodStartUtc,
    DateTime PeriodEndUtc,
    string CurrencyCode,
    decimal TargetAmount,
    string? Notes);

public sealed record UpdateBudgetTargetRequest(
    decimal TargetAmount,
    string? Name,
    string? Notes,
    string Reason,
    long ExpectedVersion);

public sealed record BudgetLifecycleActionRequest(
    string Reason,
    long ExpectedVersion);

public sealed record BudgetSummaryDto(
    Guid Id,
    string Code,
    string Name,
    Guid? SiteId,
    string? SiteCode,
    WorkOrderCategory? Category,
    string? CostCenter,
    BudgetPeriodType PeriodType,
    DateTime PeriodStartUtc,
    DateTime PeriodEndUtc,
    string CurrencyCode,
    decimal TargetAmount,
    BudgetStatus Status,
    decimal ActualAmount,
    decimal CommittedAmount,
    decimal RemainingAgainstActual,
    decimal RemainingIncludingCommitted,
    decimal VarianceAmount,
    decimal? UtilizationPercent,
    BudgetVarianceDirection Direction,
    DateTime CreatedAtUtc,
    DateTime UpdatedAtUtc,
    long Version);

public sealed record BudgetRevisionDto(
    Guid Id,
    Guid BudgetId,
    long BudgetVersion,
    decimal PreviousTargetAmount,
    decimal NewTargetAmount,
    BudgetStatus PreviousStatus,
    BudgetStatus NewStatus,
    string Reason,
    Guid ActorUserId,
    DateTime CreatedAtUtc);

public sealed record PagedBudgetResponse<T>(
    IReadOnlyList<T> Items,
    int TotalCount,
    int Page,
    int PageSize);

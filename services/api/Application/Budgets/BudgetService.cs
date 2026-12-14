using MaintenX.Api.Domain.Budgets;
using MaintenX.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace MaintenX.Api.Application.Budgets;

public sealed record CreateBudgetRequest(
    string Code,
    string Name,
    BudgetPeriodType PeriodType,
    DateTime PeriodStartUtc,
    DateTime PeriodEndUtc,
    decimal TargetAmount,
    string CurrencyCode = "USD",
    string? Notes = null);

public sealed record BudgetSummaryDto(
    Guid Id,
    string Code,
    string Name,
    BudgetPeriodType PeriodType,
    DateTime PeriodStartUtc,
    DateTime PeriodEndUtc,
    decimal TargetAmount,
    string CurrencyCode,
    BudgetStatus Status);

public sealed class BudgetService(MaintenXDbContext db)
{
    public async Task<IReadOnlyList<BudgetSummaryDto>> GetBudgetsAsync(
        Guid tenantId,
        CancellationToken ct = default)
    {
        return await db.Set<MaintenanceBudget>()
            .AsNoTracking()
            .Where(b => b.TenantId == tenantId)
            .OrderByDescending(b => b.PeriodStartUtc)
            .ThenBy(b => b.Code)
            .Select(b => new BudgetSummaryDto(
                b.Id,
                b.Code,
                b.Name,
                b.PeriodType,
                b.PeriodStartUtc,
                b.PeriodEndUtc,
                b.TargetAmount,
                b.CurrencyCode,
                b.Status))
            .ToListAsync(ct);
    }

    public async Task<BudgetSummaryDto> CreateBudgetAsync(
        Guid tenantId,
        Guid ownerUserId,
        CreateBudgetRequest request,
        CancellationToken ct = default)
    {
        var budget = MaintenanceBudget.Create(
            tenantId: tenantId,
            code: request.Code,
            name: request.Name,
            siteId: null,
            category: null,
            costCenter: null,
            periodType: request.PeriodType,
            periodStartUtc: request.PeriodStartUtc,
            periodEndUtc: request.PeriodEndUtc,
            currencyCode: request.CurrencyCode,
            targetAmount: request.TargetAmount,
            ownerUserId: ownerUserId,
            notes: request.Notes,
            nowUtc: DateTime.UtcNow);

        db.Set<MaintenanceBudget>().Add(budget);
        await db.SaveChangesAsync(ct);

        return new BudgetSummaryDto(
            budget.Id,
            budget.Code,
            budget.Name,
            budget.PeriodType,
            budget.PeriodStartUtc,
            budget.PeriodEndUtc,
            budget.TargetAmount,
            budget.CurrencyCode,
            budget.Status);
    }
}

public static class BudgetServiceExtensions
{
    public static IServiceCollection AddBudgetModule(this IServiceCollection services)
    {
        services.AddScoped<BudgetService>();
        return services;
    }
}

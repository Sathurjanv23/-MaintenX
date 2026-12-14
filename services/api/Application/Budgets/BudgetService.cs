using MaintenX.Api.Domain.Budgets;
using MaintenX.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace MaintenX.Api.Application.Budgets;

public sealed record CreateBudgetRequest(
    int FiscalYear,
    string Name,
    decimal AllocatedAmount,
    string Currency = "USD");

public sealed record BudgetSummaryDto(
    Guid Id,
    int FiscalYear,
    string Name,
    decimal AllocatedAmount,
    decimal CommittedAmount,
    decimal ActualSpentAmount,
    string Currency);

public sealed class BudgetService(MaintenXDbContext db)
{
    public async Task<IReadOnlyList<BudgetSummaryDto>> GetBudgetsAsync(
        Guid tenantId,
        int? fiscalYear,
        CancellationToken ct = default)
    {
        var query = db.Set<MaintenanceBudget>()
            .AsNoTracking()
            .Where(b => b.TenantId == tenantId);

        if (fiscalYear.HasValue)
        {
            query = query.Where(b => b.FiscalYear == fiscalYear.Value);
        }

        return await query
            .OrderByDescending(b => b.FiscalYear)
            .ThenBy(b => b.Name)
            .Select(b => new BudgetSummaryDto(
                b.Id,
                b.FiscalYear,
                b.Name,
                b.AllocatedAmount,
                b.CommittedAmount,
                b.ActualSpentAmount,
                b.Currency))
            .ToListAsync(ct);
    }

    public async Task<BudgetSummaryDto> CreateBudgetAsync(
        Guid tenantId,
        CreateBudgetRequest request,
        CancellationToken ct = default)
    {
        if (request.AllocatedAmount < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(request), "AllocatedAmount must be non-negative.");
        }

        var budget = new MaintenanceBudget
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            FiscalYear = request.FiscalYear,
            Name = request.Name.Trim(),
            AllocatedAmount = request.AllocatedAmount,
            CommittedAmount = 0m,
            ActualSpentAmount = 0m,
            Currency = string.IsNullOrWhiteSpace(request.Currency) ? "USD" : request.Currency.Trim().ToUpperInvariant(),
            CreatedAtUtc = DateTime.UtcNow,
            UpdatedAtUtc = DateTime.UtcNow
        };

        db.Set<MaintenanceBudget>().Add(budget);
        await db.SaveChangesAsync(ct);

        return new BudgetSummaryDto(
            budget.Id,
            budget.FiscalYear,
            budget.Name,
            budget.AllocatedAmount,
            budget.CommittedAmount,
            budget.ActualSpentAmount,
            budget.Currency);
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

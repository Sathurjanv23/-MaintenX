namespace MaintenX.Api.Application.Budgets;

using System.Data;
using MaintenX.Api.Application.Authorization.Contracts;
using MaintenX.Api.Application.Authorization.Services;
using MaintenX.Api.Application.Budgets.Contracts;
using MaintenX.Api.Application.WorkOrders.Services;
using MaintenX.Api.Common.Modules;
using MaintenX.Api.Domain.Authorization;
using MaintenX.Api.Domain.Budgets;
using MaintenX.Api.Domain.Inventory;
using MaintenX.Api.Domain.Tenants;
using MaintenX.Api.Domain.WorkOrders;
using MaintenX.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

public interface IBudgetService
{
    Task<BudgetOperationResult<PagedBudgetResponse<BudgetSummaryDto>>> ListBudgetsAsync(
        Guid? siteId = null,
        BudgetStatus? status = null,
        BudgetPeriodType? periodType = null,
        int page = 1,
        int pageSize = 50,
        CancellationToken ct = default);

    Task<BudgetOperationResult<BudgetSummaryDto>> GetBudgetByIdAsync(Guid budgetId, CancellationToken ct = default);
    Task<BudgetOperationResult<BudgetSummaryDto>> CreateBudgetAsync(CreateBudgetRequest req, CancellationToken ct = default);
    Task<BudgetOperationResult<BudgetSummaryDto>> UpdateBudgetTargetAsync(Guid budgetId, UpdateBudgetTargetRequest req, CancellationToken ct = default);
    Task<BudgetOperationResult<BudgetSummaryDto>> ActivateBudgetAsync(Guid budgetId, BudgetLifecycleActionRequest req, CancellationToken ct = default);
    Task<BudgetOperationResult<BudgetSummaryDto>> CloseBudgetAsync(Guid budgetId, BudgetLifecycleActionRequest req, CancellationToken ct = default);
    Task<BudgetOperationResult<IReadOnlyList<BudgetRevisionDto>>> ListBudgetRevisionsAsync(Guid budgetId, CancellationToken ct = default);
}

public sealed class BudgetService : IBudgetService
{
    private readonly MaintenXDbContext _dbContext;
    private readonly ITenantPermissionEvaluator _permissionEvaluator;
    private readonly ISiteAccessEvaluator _siteAccessEvaluator;
    private readonly TimeProvider _timeProvider;

    public BudgetService(
        MaintenXDbContext dbContext,
        ITenantPermissionEvaluator permissionEvaluator,
        ISiteAccessEvaluator siteAccessEvaluator,
        TimeProvider timeProvider)
    {
        _dbContext = dbContext ?? throw new ArgumentNullException(nameof(dbContext));
        _permissionEvaluator = permissionEvaluator ?? throw new ArgumentNullException(nameof(permissionEvaluator));
        _siteAccessEvaluator = siteAccessEvaluator ?? throw new ArgumentNullException(nameof(siteAccessEvaluator));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
    }

    public async Task<BudgetOperationResult<PagedBudgetResponse<BudgetSummaryDto>>> ListBudgetsAsync(
        Guid? siteId = null,
        BudgetStatus? status = null,
        BudgetPeriodType? periodType = null,
        int page = 1,
        int pageSize = 50,
        CancellationToken ct = default)
    {
        var auth = await _permissionEvaluator.EvaluateAsync(PermissionCatalog.Tenant.BudgetsRead, cancellationToken: ct);
        if (!auth.IsAllowed) return FailAuth<PagedBudgetResponse<BudgetSummaryDto>>(auth);

        var tenantId = auth.TenantId!.Value;
        var normPage = Math.Max(1, page);
        var normSize = Math.Clamp(pageSize, 1, 200);

        var allowedSiteIds = await _siteAccessEvaluator.GetAccessibleSiteIdsAsync(
            tenantId, auth.MembershipId!.Value, auth.TenantRole!.Value, ct);
        var hasTenantWideAuthority = auth.TenantRole!.Value is TenantMembershipRole.Owner or TenantMembershipRole.Administrator;

        if (siteId.HasValue && allowedSiteIds is not null && !allowedSiteIds.Contains(siteId.Value))
        {
            return BudgetOperationResult<PagedBudgetResponse<BudgetSummaryDto>>.Fail(
                BudgetOperationErrorKind.Forbidden, "SITE_ACCESS_DENIED", "You do not have site access for this site.");
        }

        var query = _dbContext.MaintenanceBudgets.AsNoTracking()
            .Where(b => b.TenantId == tenantId);

        if (allowedSiteIds is not null)
        {
            query = query.Where(b => b.SiteId.HasValue && allowedSiteIds.Contains(b.SiteId.Value));
        }
        else if (!hasTenantWideAuthority)
        {
            query = query.Where(b => b.SiteId.HasValue);
        }

        if (siteId.HasValue) query = query.Where(b => b.SiteId == siteId.Value);
        if (status.HasValue) query = query.Where(b => b.Status == status.Value);
        if (periodType.HasValue) query = query.Where(b => b.PeriodType == periodType.Value);

        var total = await query.CountAsync(ct);
        var items = await query
            .OrderByDescending(b => b.PeriodStartUtc)
            .ThenBy(b => b.Code)
            .Skip((normPage - 1) * normSize)
            .Take(normSize)
            .ToListAsync(ct);

        var siteCodes = await LoadSiteCodesAsync(tenantId, items, ct);
        var dtos = new List<BudgetSummaryDto>(items.Count);
        foreach (var b in items)
        {
            var (actual, committed) = await ComputeCostsAsync(tenantId, b, allowedSiteIds, ct);
            dtos.Add(ToDto(b, b.SiteId.HasValue && siteCodes.TryGetValue(b.SiteId.Value, out var sc) ? sc : null, actual, committed));
        }

        return BudgetOperationResult<PagedBudgetResponse<BudgetSummaryDto>>.Success(
            new PagedBudgetResponse<BudgetSummaryDto>(dtos, total, normPage, normSize));
    }

    public async Task<BudgetOperationResult<BudgetSummaryDto>> GetBudgetByIdAsync(Guid budgetId, CancellationToken ct = default)
    {
        var auth = await _permissionEvaluator.EvaluateAsync(PermissionCatalog.Tenant.BudgetsRead, cancellationToken: ct);
        if (!auth.IsAllowed) return FailAuth<BudgetSummaryDto>(auth);

        var tenantId = auth.TenantId!.Value;
        var budget = await _dbContext.MaintenanceBudgets.AsNoTracking()
            .FirstOrDefaultAsync(b => b.TenantId == tenantId && b.Id == budgetId, ct);
        if (budget is null)
        {
            return BudgetOperationResult<BudgetSummaryDto>.Fail(BudgetOperationErrorKind.NotFound, "BUDGET_NOT_FOUND", "Budget not found.");
        }

        var accessErr = await VerifyBudgetScopeAccessAsync<BudgetSummaryDto>(auth, budget, ct);
        if (accessErr is not null) return accessErr;

        var allowedSiteIds = await _siteAccessEvaluator.GetAccessibleSiteIdsAsync(
            tenantId, auth.MembershipId!.Value, auth.TenantRole!.Value, ct);
        var siteCodes = await LoadSiteCodesAsync(tenantId, [budget], ct);
        var (actual, committed) = await ComputeCostsAsync(tenantId, budget, allowedSiteIds, ct);

        return BudgetOperationResult<BudgetSummaryDto>.Success(
            ToDto(budget, budget.SiteId.HasValue && siteCodes.TryGetValue(budget.SiteId.Value, out var sc) ? sc : null, actual, committed));
    }

    public async Task<BudgetOperationResult<BudgetSummaryDto>> CreateBudgetAsync(CreateBudgetRequest req, CancellationToken ct = default)
    {
        var auth = await _permissionEvaluator.EvaluateAsync(PermissionCatalog.Tenant.BudgetsManage, cancellationToken: ct);
        if (!auth.IsAllowed) return FailAuth<BudgetSummaryDto>(auth);

        var tenantId = auth.TenantId!.Value;
        var now = _timeProvider.GetUtcNow().UtcDateTime;

        string? siteCode = null;
        if (req.SiteId.HasValue)
        {
            var site = await _dbContext.Sites.AsNoTracking()
                .FirstOrDefaultAsync(s => s.TenantId == tenantId && s.Id == req.SiteId.Value, ct);
            if (site is null)
            {
                return BudgetOperationResult<BudgetSummaryDto>.Fail(BudgetOperationErrorKind.NotFound, "SITE_NOT_FOUND", "Site not found.");
            }
            if (!await _siteAccessEvaluator.HasSiteAccessAsync(tenantId, auth.MembershipId!.Value, auth.TenantRole!.Value, site.Id, ct))
            {
                return BudgetOperationResult<BudgetSummaryDto>.Fail(BudgetOperationErrorKind.Forbidden, "SITE_ACCESS_DENIED", "You do not have access to the specified site.");
            }
            siteCode = site.Code;
        }
        else if (auth.TenantRole!.Value is not (TenantMembershipRole.Owner or TenantMembershipRole.Administrator))
        {
            return BudgetOperationResult<BudgetSummaryDto>.Fail(BudgetOperationErrorKind.Forbidden, "TENANT_SCOPE_DENIED", "Only owners and administrators can create tenant-wide budgets.");
        }

        MaintenanceBudget budget;
        try
        {
            budget = MaintenanceBudget.Create(
                tenantId, req.Code, req.Name, req.SiteId, req.Category, req.CostCenter,
                req.PeriodType, req.PeriodStartUtc, req.PeriodEndUtc, req.CurrencyCode,
                req.TargetAmount, auth.UserId!.Value, req.Notes, now);
        }
        catch (Exception ex) when (ex is ArgumentException or ArgumentOutOfRangeException)
        {
            return BudgetOperationResult<BudgetSummaryDto>.Fail(BudgetOperationErrorKind.Validation, "INVALID_BUDGET", ex.Message);
        }

        var exists = await _dbContext.MaintenanceBudgets.AsNoTracking()
            .AnyAsync(b => b.TenantId == tenantId && b.Code == budget.Code, ct);
        if (exists)
        {
            return BudgetOperationResult<BudgetSummaryDto>.Fail(BudgetOperationErrorKind.Conflict, "DUPLICATE_BUDGET_CODE", $"Budget code '{budget.Code}' already exists.");
        }

        _dbContext.MaintenanceBudgets.Add(budget);
        _dbContext.TenantAuditEvents.Add(TenantAuditEvent.Create(
            tenantId, auth.UserId!.Value, "MaintenanceBudgetCreated", "None", budget.Status.ToString(),
            $"Created budget {budget.Code} ({budget.CurrencyCode} {budget.TargetAmount})", now));

        await _dbContext.SaveChangesAsync(ct);

        var allowedSiteIds = await _siteAccessEvaluator.GetAccessibleSiteIdsAsync(
            tenantId, auth.MembershipId!.Value, auth.TenantRole!.Value, ct);
        var (actual, committed) = await ComputeCostsAsync(tenantId, budget, allowedSiteIds, ct);
        return BudgetOperationResult<BudgetSummaryDto>.Success(ToDto(budget, siteCode, actual, committed));
    }

    public async Task<BudgetOperationResult<BudgetSummaryDto>> UpdateBudgetTargetAsync(
        Guid budgetId, UpdateBudgetTargetRequest req, CancellationToken ct = default)
    {
        var auth = await _permissionEvaluator.EvaluateAsync(PermissionCatalog.Tenant.BudgetsManage, cancellationToken: ct);
        if (!auth.IsAllowed) return FailAuth<BudgetSummaryDto>(auth);

        var tenantId = auth.TenantId!.Value;
        var now = _timeProvider.GetUtcNow().UtcDateTime;

        var budget = await _dbContext.MaintenanceBudgets
            .FirstOrDefaultAsync(b => b.TenantId == tenantId && b.Id == budgetId, ct);
        if (budget is null)
        {
            return BudgetOperationResult<BudgetSummaryDto>.Fail(BudgetOperationErrorKind.NotFound, "BUDGET_NOT_FOUND", "Budget not found.");
        }

        var accessErr = await VerifyBudgetScopeAccessAsync<BudgetSummaryDto>(auth, budget, ct);
        if (accessErr is not null) return accessErr;

        if (budget.Version != req.ExpectedVersion)
        {
            return BudgetOperationResult<BudgetSummaryDto>.Fail(BudgetOperationErrorKind.Conflict, "CONCURRENCY_CONFLICT", "Budget was modified concurrently.");
        }

        MaintenanceBudgetRevision rev;
        try
        {
            rev = budget.UpdateTarget(req.TargetAmount, req.Name, req.Notes, req.Reason, auth.UserId!.Value, now);
        }
        catch (InvalidOperationException ex)
        {
            return BudgetOperationResult<BudgetSummaryDto>.Fail(BudgetOperationErrorKind.Conflict, "BUDGET_INVALID_STATE", ex.Message);
        }
        catch (Exception ex) when (ex is ArgumentException or ArgumentOutOfRangeException)
        {
            return BudgetOperationResult<BudgetSummaryDto>.Fail(BudgetOperationErrorKind.Validation, "INVALID_BUDGET_UPDATE", ex.Message);
        }

        _dbContext.MaintenanceBudgetRevisions.Add(rev);
        _dbContext.TenantAuditEvents.Add(TenantAuditEvent.Create(
            tenantId, auth.UserId!.Value, "MaintenanceBudgetUpdated", rev.PreviousStatus.ToString(), rev.NewStatus.ToString(),
            $"Updated budget {budget.Code} target {rev.PreviousTargetAmount} -> {rev.NewTargetAmount}: {rev.Reason}", now));

        await _dbContext.SaveChangesAsync(ct);

        var allowedSiteIds = await _siteAccessEvaluator.GetAccessibleSiteIdsAsync(
            tenantId, auth.MembershipId!.Value, auth.TenantRole!.Value, ct);
        var siteCodes = await LoadSiteCodesAsync(tenantId, [budget], ct);
        var (actual, committed) = await ComputeCostsAsync(tenantId, budget, allowedSiteIds, ct);
        return BudgetOperationResult<BudgetSummaryDto>.Success(
            ToDto(budget, budget.SiteId.HasValue && siteCodes.TryGetValue(budget.SiteId.Value, out var sc) ? sc : null, actual, committed));
    }

    public async Task<BudgetOperationResult<BudgetSummaryDto>> ActivateBudgetAsync(
        Guid budgetId, BudgetLifecycleActionRequest req, CancellationToken ct = default)
    {
        var auth = await _permissionEvaluator.EvaluateAsync(PermissionCatalog.Tenant.BudgetsApprove, cancellationToken: ct);
        if (!auth.IsAllowed) return FailAuth<BudgetSummaryDto>(auth);

        var tenantId = auth.TenantId!.Value;
        var now = _timeProvider.GetUtcNow().UtcDateTime;

        var budget = await _dbContext.MaintenanceBudgets
            .FirstOrDefaultAsync(b => b.TenantId == tenantId && b.Id == budgetId, ct);
        if (budget is null)
        {
            return BudgetOperationResult<BudgetSummaryDto>.Fail(BudgetOperationErrorKind.NotFound, "BUDGET_NOT_FOUND", "Budget not found.");
        }

        var accessErr = await VerifyBudgetScopeAccessAsync<BudgetSummaryDto>(auth, budget, ct);
        if (accessErr is not null) return accessErr;

        if (budget.Version != req.ExpectedVersion)
        {
            return BudgetOperationResult<BudgetSummaryDto>.Fail(BudgetOperationErrorKind.Conflict, "CONCURRENCY_CONFLICT", "Budget was modified concurrently.");
        }

        MaintenanceBudgetRevision rev;
        try
        {
            rev = budget.Activate(auth.UserId!.Value, req.Reason, now);
        }
        catch (InvalidOperationException ex)
        {
            return BudgetOperationResult<BudgetSummaryDto>.Fail(BudgetOperationErrorKind.Conflict, "BUDGET_INVALID_STATE", ex.Message);
        }
        catch (ArgumentException ex)
        {
            return BudgetOperationResult<BudgetSummaryDto>.Fail(BudgetOperationErrorKind.Validation, "INVALID_BUDGET_ACTION", ex.Message);
        }

        _dbContext.MaintenanceBudgetRevisions.Add(rev);
        _dbContext.TenantAuditEvents.Add(TenantAuditEvent.Create(
            tenantId, auth.UserId!.Value, "MaintenanceBudgetActivated", rev.PreviousStatus.ToString(), rev.NewStatus.ToString(),
            $"Activated budget {budget.Code}: {rev.Reason}", now));

        await _dbContext.SaveChangesAsync(ct);

        var allowedSiteIds = await _siteAccessEvaluator.GetAccessibleSiteIdsAsync(
            tenantId, auth.MembershipId!.Value, auth.TenantRole!.Value, ct);
        var siteCodes = await LoadSiteCodesAsync(tenantId, [budget], ct);
        var (actual, committed) = await ComputeCostsAsync(tenantId, budget, allowedSiteIds, ct);
        return BudgetOperationResult<BudgetSummaryDto>.Success(
            ToDto(budget, budget.SiteId.HasValue && siteCodes.TryGetValue(budget.SiteId.Value, out var sc) ? sc : null, actual, committed));
    }

    public async Task<BudgetOperationResult<BudgetSummaryDto>> CloseBudgetAsync(
        Guid budgetId, BudgetLifecycleActionRequest req, CancellationToken ct = default)
    {
        var auth = await _permissionEvaluator.EvaluateAsync(PermissionCatalog.Tenant.BudgetsManage, cancellationToken: ct);
        if (!auth.IsAllowed) return FailAuth<BudgetSummaryDto>(auth);

        var tenantId = auth.TenantId!.Value;
        var now = _timeProvider.GetUtcNow().UtcDateTime;

        var budget = await _dbContext.MaintenanceBudgets
            .FirstOrDefaultAsync(b => b.TenantId == tenantId && b.Id == budgetId, ct);
        if (budget is null)
        {
            return BudgetOperationResult<BudgetSummaryDto>.Fail(BudgetOperationErrorKind.NotFound, "BUDGET_NOT_FOUND", "Budget not found.");
        }

        var accessErr = await VerifyBudgetScopeAccessAsync<BudgetSummaryDto>(auth, budget, ct);
        if (accessErr is not null) return accessErr;

        if (budget.Version != req.ExpectedVersion)
        {
            return BudgetOperationResult<BudgetSummaryDto>.Fail(BudgetOperationErrorKind.Conflict, "CONCURRENCY_CONFLICT", "Budget was modified concurrently.");
        }

        MaintenanceBudgetRevision rev;
        try
        {
            rev = budget.Close(auth.UserId!.Value, req.Reason, now);
        }
        catch (InvalidOperationException ex)
        {
            return BudgetOperationResult<BudgetSummaryDto>.Fail(BudgetOperationErrorKind.Conflict, "BUDGET_INVALID_STATE", ex.Message);
        }
        catch (ArgumentException ex)
        {
            return BudgetOperationResult<BudgetSummaryDto>.Fail(BudgetOperationErrorKind.Validation, "INVALID_BUDGET_ACTION", ex.Message);
        }

        _dbContext.MaintenanceBudgetRevisions.Add(rev);
        _dbContext.TenantAuditEvents.Add(TenantAuditEvent.Create(
            tenantId, auth.UserId!.Value, "MaintenanceBudgetClosed", rev.PreviousStatus.ToString(), rev.NewStatus.ToString(),
            $"Closed budget {budget.Code}: {rev.Reason}", now));

        await _dbContext.SaveChangesAsync(ct);

        var allowedSiteIds = await _siteAccessEvaluator.GetAccessibleSiteIdsAsync(
            tenantId, auth.MembershipId!.Value, auth.TenantRole!.Value, ct);
        var siteCodes = await LoadSiteCodesAsync(tenantId, [budget], ct);
        var (actual, committed) = await ComputeCostsAsync(tenantId, budget, allowedSiteIds, ct);
        return BudgetOperationResult<BudgetSummaryDto>.Success(
            ToDto(budget, budget.SiteId.HasValue && siteCodes.TryGetValue(budget.SiteId.Value, out var sc) ? sc : null, actual, committed));
    }

    public async Task<BudgetOperationResult<IReadOnlyList<BudgetRevisionDto>>> ListBudgetRevisionsAsync(
        Guid budgetId, CancellationToken ct = default)
    {
        var auth = await _permissionEvaluator.EvaluateAsync(PermissionCatalog.Tenant.BudgetsRead, cancellationToken: ct);
        if (!auth.IsAllowed) return FailAuth<IReadOnlyList<BudgetRevisionDto>>(auth);

        var tenantId = auth.TenantId!.Value;
        var budget = await _dbContext.MaintenanceBudgets.AsNoTracking()
            .FirstOrDefaultAsync(b => b.TenantId == tenantId && b.Id == budgetId, ct);
        if (budget is null)
        {
            return BudgetOperationResult<IReadOnlyList<BudgetRevisionDto>>.Fail(
                BudgetOperationErrorKind.NotFound, "BUDGET_NOT_FOUND", "Budget not found.");
        }

        var accessErr = await VerifyBudgetScopeAccessAsync<IReadOnlyList<BudgetRevisionDto>>(auth, budget, ct);
        if (accessErr is not null) return accessErr;

        var rows = await _dbContext.MaintenanceBudgetRevisions.AsNoTracking()
            .Where(r => r.TenantId == tenantId && r.BudgetId == budgetId)
            .OrderByDescending(r => r.BudgetVersion)
            .Select(r => new BudgetRevisionDto(
                r.Id, r.BudgetId, r.BudgetVersion, r.PreviousTargetAmount, r.NewTargetAmount,
                r.PreviousStatus, r.NewStatus, r.Reason, r.ActorUserId, r.CreatedAtUtc))
            .ToListAsync(ct);

        return BudgetOperationResult<IReadOnlyList<BudgetRevisionDto>>.Success(rows);
    }

    private async Task<BudgetOperationResult<T>?> VerifyBudgetScopeAccessAsync<T>(
        PermissionEvaluationResult auth,
        MaintenanceBudget budget,
        CancellationToken ct)
    {
        if (budget.SiteId.HasValue)
        {
            if (!await _siteAccessEvaluator.HasSiteAccessAsync(
                    auth.TenantId!.Value, auth.MembershipId!.Value, auth.TenantRole!.Value, budget.SiteId.Value, ct))
            {
                return BudgetOperationResult<T>.Fail(
                    BudgetOperationErrorKind.Forbidden, "SITE_ACCESS_DENIED", "You do not have site access for this budget.");
            }
        }
        else if (auth.TenantRole!.Value is not (TenantMembershipRole.Owner or TenantMembershipRole.Administrator))
        {
            return BudgetOperationResult<T>.Fail(
                BudgetOperationErrorKind.Forbidden, "TENANT_SCOPE_DENIED", "You do not have access to tenant-wide budgets.");
        }

        return null;
    }

    private async Task<(decimal Actual, decimal Committed)> ComputeCostsAsync(
        Guid tenantId,
        MaintenanceBudget budget,
        IReadOnlySet<Guid>? allowedSiteIds,
        CancellationToken ct)
    {
        // Actuals: non-cancelled work orders in [PeriodStartUtc, PeriodEndUtc) by resolution instant or reported instant
        var woQuery = _dbContext.WorkOrders.AsNoTracking()
            .Where(w => w.TenantId == tenantId && w.Status != WorkOrderStatus.Cancelled);

        if (budget.SiteId.HasValue)
        {
            woQuery = woQuery.Where(w => w.SiteId == budget.SiteId.Value);
        }
        else if (allowedSiteIds is not null)
        {
            woQuery = woQuery.Where(w => allowedSiteIds.Contains(w.SiteId));
        }

        if (budget.Category.HasValue)
        {
            woQuery = woQuery.Where(w => w.Category == budget.Category.Value);
        }

        var actual = await woQuery
            .Where(w =>
                (w.CompletedAtUtc ?? w.ClosedAtUtc ?? w.ReportedAtUtc) >= budget.PeriodStartUtc &&
                (w.CompletedAtUtc ?? w.ClosedAtUtc ?? w.ReportedAtUtc) < budget.PeriodEndUtc)
            .SumAsync(w => (decimal?)(w.LaborCost + w.PartsCost), ct) ?? 0m;

        // Committed: remaining unconsumed value of active/partial part reservations on non-closed/non-cancelled work orders
        var committed = await (
            from r in _dbContext.WorkOrderPartReservations.AsNoTracking()
            join w in woQuery on r.WorkOrderId equals w.Id
            where r.TenantId == tenantId
                && w.Status != WorkOrderStatus.Closed
                && (r.Status == WorkOrderPartReservationStatus.Active || r.Status == WorkOrderPartReservationStatus.PartiallyConsumed)
                && w.ReportedAtUtc >= budget.PeriodStartUtc
                && w.ReportedAtUtc < budget.PeriodEndUtc
            select (decimal?)((r.ReservedQuantity - r.ConsumedQuantity) * r.UnitCostSnapshot)
        ).SumAsync(ct) ?? 0m;

        return (decimal.Round(actual, 4, MidpointRounding.AwayFromZero),
                decimal.Round(committed, 4, MidpointRounding.AwayFromZero));
    }

    private async Task<Dictionary<Guid, string>> LoadSiteCodesAsync(
        Guid tenantId,
        IReadOnlyList<MaintenanceBudget> budgets,
        CancellationToken ct)
    {
        var siteIds = budgets.Where(b => b.SiteId.HasValue).Select(b => b.SiteId!.Value).Distinct().ToList();
        if (siteIds.Count == 0) return new Dictionary<Guid, string>();

        return await _dbContext.Sites.AsNoTracking()
            .Where(s => s.TenantId == tenantId && siteIds.Contains(s.Id))
            .ToDictionaryAsync(s => s.Id, s => s.Code, ct);
    }

    private static BudgetSummaryDto ToDto(MaintenanceBudget b, string? siteCode, decimal actual, decimal committed)
    {
        var variance = BudgetVarianceCalculator.Compute(b.TargetAmount, actual, committed);
        return new BudgetSummaryDto(
            b.Id, b.Code, b.Name, b.SiteId, siteCode, b.Category, b.CostCenter,
            b.PeriodType, b.PeriodStartUtc, b.PeriodEndUtc, b.CurrencyCode, b.TargetAmount,
            b.Status, variance.ActualAmount, variance.CommittedAmount,
            variance.RemainingAgainstActual, variance.RemainingIncludingCommitted,
            variance.VarianceAmount, variance.UtilizationPercent, variance.Direction,
            b.CreatedAtUtc, b.UpdatedAtUtc, b.Version);
    }

    private static BudgetOperationResult<T> FailAuth<T>(PermissionEvaluationResult auth) =>
        string.Equals(auth.DenialReason, "Unauthenticated", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(auth.DenialReason, "MissingTenantContext", StringComparison.OrdinalIgnoreCase)
            ? BudgetOperationResult<T>.Fail(BudgetOperationErrorKind.Unauthorized, auth.DenialReason ?? "UNAUTHORIZED", "Authentication is required.")
            : BudgetOperationResult<T>.Fail(BudgetOperationErrorKind.Forbidden, auth.DenialReason ?? "FORBIDDEN", "Permission denied.");
}

public static class BudgetServiceExtensions
{
    public static IServiceCollection AddBudgetModule(this IServiceCollection services)
    {
        services.AddScoped<IBudgetService, BudgetService>();
        services.AddSingleton<IModule, BudgetsModule>();
        return services;
    }
}

namespace MaintenX.Api.Application.Analytics.Services;

using MaintenX.Api.Application.Analytics.Contracts;
using MaintenX.Api.Application.Authorization.Contracts;
using MaintenX.Api.Application.Authorization.Services;
using MaintenX.Api.Application.WorkOrders.Services;
using MaintenX.Api.Domain.Authorization;
using MaintenX.Api.Domain.WorkOrders;
using MaintenX.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

public interface IAnalyticsQueryService
{
    Task<AnalyticsOperationResult<ExecutiveOverviewResponse>> GetOverviewAsync(
        AnalyticsQueryFilter filter,
        CancellationToken ct = default);

    Task<AnalyticsOperationResult<SlaAnalyticsResponse>> GetSlaAsync(
        AnalyticsQueryFilter filter,
        CancellationToken ct = default);

    Task<AnalyticsOperationResult<CostAnalyticsResponse>> GetCostsAsync(
        AnalyticsQueryFilter filter,
        CancellationToken ct = default);

    Task<AnalyticsOperationResult<WorkloadAnalyticsResponse>> GetWorkloadAsync(
        AnalyticsQueryFilter filter,
        CancellationToken ct = default);

    Task<AnalyticsOperationResult<AssetRepeatFailuresResponse>> GetAssetRepeatFailuresAsync(
        AnalyticsQueryFilter filter,
        int maxResults = 15,
        CancellationToken ct = default);

    Task<AnalyticsOperationResult<string>> ExportWorkOrdersCsvAsync(
        AnalyticsQueryFilter filter,
        CancellationToken ct = default);
}

public sealed class AnalyticsQueryService : IAnalyticsQueryService
{
    private const int MaxQueryDays = 366;
    private const int MaxFactRows = 10000;

    private readonly MaintenXDbContext _dbContext;
    private readonly ITenantPermissionEvaluator _permissionEvaluator;
    private readonly ISiteAccessEvaluator _siteAccessEvaluator;
    private readonly TimeProvider _timeProvider;

    public AnalyticsQueryService(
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

    public async Task<AnalyticsOperationResult<ExecutiveOverviewResponse>> GetOverviewAsync(
        AnalyticsQueryFilter filter,
        CancellationToken ct = default)
    {
        var asOf = _timeProvider.GetUtcNow().UtcDateTime;
        var factsRes = await LoadAuthorizedFactsAsync(PermissionCatalog.Tenant.WorkOrdersRead, filter, ct);
        if (!factsRes.IsSuccess) return FailCopy<ExecutiveOverviewResponse, IReadOnlyList<AnalyticsWorkOrderFact>>(factsRes);
        return AnalyticsOperationResult<ExecutiveOverviewResponse>.Success(
            AnalyticsCalculator.ComputeOverview(factsRes.Data!, filter.FromUtc, filter.ToUtc, asOf));
    }

    public async Task<AnalyticsOperationResult<SlaAnalyticsResponse>> GetSlaAsync(
        AnalyticsQueryFilter filter,
        CancellationToken ct = default)
    {
        var asOf = _timeProvider.GetUtcNow().UtcDateTime;
        var factsRes = await LoadAuthorizedFactsAsync(PermissionCatalog.Tenant.WorkOrdersRead, filter, ct);
        if (!factsRes.IsSuccess) return FailCopy<SlaAnalyticsResponse, IReadOnlyList<AnalyticsWorkOrderFact>>(factsRes);
        return AnalyticsOperationResult<SlaAnalyticsResponse>.Success(
            AnalyticsCalculator.ComputeSla(factsRes.Data!, filter.FromUtc, filter.ToUtc, asOf));
    }

    public async Task<AnalyticsOperationResult<CostAnalyticsResponse>> GetCostsAsync(
        AnalyticsQueryFilter filter,
        CancellationToken ct = default)
    {
        var asOf = _timeProvider.GetUtcNow().UtcDateTime;
        var factsRes = await LoadAuthorizedFactsAsync(PermissionCatalog.Tenant.AuditRead, filter, ct);
        if (!factsRes.IsSuccess) return FailCopy<CostAnalyticsResponse, IReadOnlyList<AnalyticsWorkOrderFact>>(factsRes);
        return AnalyticsOperationResult<CostAnalyticsResponse>.Success(
            AnalyticsCalculator.ComputeCosts(factsRes.Data!, filter.FromUtc, filter.ToUtc, asOf));
    }

    public async Task<AnalyticsOperationResult<WorkloadAnalyticsResponse>> GetWorkloadAsync(
        AnalyticsQueryFilter filter,
        CancellationToken ct = default)
    {
        var asOf = _timeProvider.GetUtcNow().UtcDateTime;
        var factsRes = await LoadAuthorizedFactsAsync(PermissionCatalog.Tenant.WorkOrdersRead, filter, ct);
        if (!factsRes.IsSuccess) return FailCopy<WorkloadAnalyticsResponse, IReadOnlyList<AnalyticsWorkOrderFact>>(factsRes);
        return AnalyticsOperationResult<WorkloadAnalyticsResponse>.Success(
            AnalyticsCalculator.ComputeWorkload(factsRes.Data!, filter.FromUtc, filter.ToUtc, asOf));
    }

    public async Task<AnalyticsOperationResult<AssetRepeatFailuresResponse>> GetAssetRepeatFailuresAsync(
        AnalyticsQueryFilter filter,
        int maxResults = 15,
        CancellationToken ct = default)
    {
        var asOf = _timeProvider.GetUtcNow().UtcDateTime;
        var factsRes = await LoadAuthorizedFactsAsync(PermissionCatalog.Tenant.WorkOrdersRead, filter, ct);
        if (!factsRes.IsSuccess) return FailCopy<AssetRepeatFailuresResponse, IReadOnlyList<AnalyticsWorkOrderFact>>(factsRes);
        return AnalyticsOperationResult<AssetRepeatFailuresResponse>.Success(
            AnalyticsCalculator.ComputeAssetRepeatFailures(factsRes.Data!, filter.FromUtc, filter.ToUtc, asOf, maxResults));
    }

    public async Task<AnalyticsOperationResult<string>> ExportWorkOrdersCsvAsync(
        AnalyticsQueryFilter filter,
        CancellationToken ct = default)
    {
        var factsRes = await LoadAuthorizedFactsAsync(PermissionCatalog.Tenant.AuditRead, filter, ct);
        if (!factsRes.IsSuccess) return FailCopy<string, IReadOnlyList<AnalyticsWorkOrderFact>>(factsRes);
        return AnalyticsOperationResult<string>.Success(AnalyticsCalculator.BuildWorkOrdersCsv(factsRes.Data!));
    }

    private async Task<AnalyticsOperationResult<IReadOnlyList<AnalyticsWorkOrderFact>>> LoadAuthorizedFactsAsync(
        PermissionKey requiredPermission,
        AnalyticsQueryFilter filter,
        CancellationToken ct)
    {
        if (filter.FromUtc > filter.ToUtc || (filter.ToUtc - filter.FromUtc).TotalDays > MaxQueryDays)
        {
            return AnalyticsOperationResult<IReadOnlyList<AnalyticsWorkOrderFact>>.Fail(
                AnalyticsOperationErrorKind.Validation,
                "INVALID_DATE_RANGE",
                $"Date range must be valid and at most {MaxQueryDays} days.");
        }

        var auth = await _permissionEvaluator.EvaluateAsync(requiredPermission, cancellationToken: ct);
        if (!auth.IsAllowed)
        {
            return MapAuthFailure<IReadOnlyList<AnalyticsWorkOrderFact>>(auth);
        }

        var tenantId = auth.TenantId!.Value;
        var membershipId = auth.MembershipId!.Value;
        var role = auth.TenantRole!.Value;

        IReadOnlySet<Guid>? allowedSites = null;
        if (filter.SiteId.HasValue)
        {
            if (filter.SiteId.Value == Guid.Empty)
            {
                return AnalyticsOperationResult<IReadOnlyList<AnalyticsWorkOrderFact>>.Fail(
                    AnalyticsOperationErrorKind.Validation,
                    "INVALID_SITE_ID",
                    "SiteId must be a valid non-empty identifier.");
            }

            var hasAccess = await _siteAccessEvaluator.HasSiteAccessAsync(
                tenantId, membershipId, role, filter.SiteId.Value, ct);
            if (!hasAccess)
            {
                return AnalyticsOperationResult<IReadOnlyList<AnalyticsWorkOrderFact>>.Fail(
                    AnalyticsOperationErrorKind.Forbidden,
                    "SITE_ACCESS_DENIED",
                    "You are not authorized to access analytics for the requested site.");
            }
        }
        else
        {
            allowedSites = await _siteAccessEvaluator.GetAuthorizedSiteIdsAsync(tenantId, membershipId, role, ct);
            if (allowedSites is not null && allowedSites.Count == 0)
            {
                return AnalyticsOperationResult<IReadOnlyList<AnalyticsWorkOrderFact>>.Success(
                    Array.Empty<AnalyticsWorkOrderFact>());
            }
        }

        var query = _dbContext.WorkOrders
            .AsNoTracking()
            .Where(w => w.TenantId == tenantId &&
                        w.ReportedAtUtc >= filter.FromUtc &&
                        w.ReportedAtUtc <= filter.ToUtc);

        if (filter.SiteId.HasValue)
        {
            query = query.Where(w => w.SiteId == filter.SiteId.Value);
        }
        else if (allowedSites is not null)
        {
            var siteIds = allowedSites.ToList();
            query = query.Where(w => siteIds.Contains(w.SiteId));
        }

        if (filter.Priority.HasValue)
        {
            query = query.Where(w => w.Priority == filter.Priority.Value);
        }

        if (filter.Category.HasValue)
        {
            query = query.Where(w => w.Category == filter.Category.Value);
        }

        var facts = await (
            from w in query
            join s in _dbContext.Sites.AsNoTracking() on new { w.TenantId, w.SiteId } equals new { s.TenantId, SiteId = s.Id }
            join a in _dbContext.Assets.AsNoTracking() on new { w.TenantId, AssetId = w.AssetId } equals new { a.TenantId, AssetId = (Guid?)a.Id } into assetJoin
            from a in assetJoin.DefaultIfEmpty()
            orderby w.ReportedAtUtc descending
            select new AnalyticsWorkOrderFact(
                w.Id,
                w.ReferenceNumber,
                w.Title,
                w.SiteId,
                s.SiteCode,
                s.Name,
                w.AssetId,
                a != null ? a.AssetTag : null,
                a != null ? a.Name : null,
                w.AssignedToUserId,
                w.Category,
                w.Priority,
                w.Status,
                w.MaintenanceScheduleId != null,
                w.ReportedAtUtc,
                w.TriagedAtUtc,
                w.AssignedAtUtc,
                w.ActualStartedAtUtc,
                w.ScheduledDueAtUtc,
                w.CompletedAtUtc,
                w.ClosedAtUtc,
                w.LaborMinutes,
                w.LaborCost,
                w.PartsCost))
            .Take(MaxFactRows)
            .ToListAsync(ct);

        return AnalyticsOperationResult<IReadOnlyList<AnalyticsWorkOrderFact>>.Success(facts);
    }

    private static AnalyticsOperationResult<TTarget> FailCopy<TTarget, TSource>(AnalyticsOperationResult<TSource> source) =>
        AnalyticsOperationResult<TTarget>.Fail(
            source.ErrorKind,
            source.ErrorCode ?? "ANALYTICS_ERROR",
            source.ErrorMessage ?? "Analytics operation failed.");

    private static AnalyticsOperationResult<T> MapAuthFailure<T>(PermissionEvaluationResult auth) =>
        string.Equals(auth.DenialReason, "Unauthenticated", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(auth.DenialReason, "MissingTenantContext", StringComparison.OrdinalIgnoreCase)
            ? AnalyticsOperationResult<T>.Fail(
                AnalyticsOperationErrorKind.Unauthorized,
                auth.DenialReason ?? "UNAUTHORIZED",
                "Authentication is required.")
            : AnalyticsOperationResult<T>.Fail(
                AnalyticsOperationErrorKind.Forbidden,
                auth.DenialReason ?? "FORBIDDEN",
                "You do not have permission to access executive analytics.");
}

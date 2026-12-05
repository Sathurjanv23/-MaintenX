namespace MaintenX.Api.Application.Tenancy.Services;

using MaintenX.Api.Application.Authorization.Services;
using MaintenX.Api.Application.Tenancy.Contracts;
using MaintenX.Api.Domain.Authorization;
using MaintenX.Api.Domain.Tenants;
using MaintenX.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

/// <summary>
/// Server-side implementation of <see cref="IPlatformTenantReviewService"/>.
/// Strictly authorizes every operation via <see cref="IPlatformGrantResolver"/>
/// requiring <see cref="PermissionCatalog.Platform.TenantsRead"/>.
/// </summary>
public sealed class PlatformTenantReviewService : IPlatformTenantReviewService
{
    private const int MaxPageSize = 100;
    private const int MaxAuditHistoryCount = 20;

    private readonly MaintenXDbContext _dbContext;
    private readonly IPlatformGrantResolver _platformGrantResolver;
    private readonly ILogger<PlatformTenantReviewService> _logger;

    public PlatformTenantReviewService(
        MaintenXDbContext dbContext,
        IPlatformGrantResolver platformGrantResolver,
        ILogger<PlatformTenantReviewService> logger)
    {
        _dbContext = dbContext ?? throw new ArgumentNullException(nameof(dbContext));
        _platformGrantResolver = platformGrantResolver ?? throw new ArgumentNullException(nameof(platformGrantResolver));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    /// <inheritdoc />
    public async Task<TenantReviewListResult> ListTenantsAsync(
        TenantReviewFilter filter,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(filter);
        cancellationToken.ThrowIfCancellationRequested();

        var authResult = await _platformGrantResolver.ResolveAsync(
            PermissionCatalog.Platform.TenantsRead,
            cancellationToken);

        if (!authResult.IsAllowed)
        {
            _logger.LogWarning("Platform tenant review listing denied. Reason: {Reason}", authResult.DenialReason);
            return TenantReviewListResult.Forbidden("Platform administrator privileges with 'platform.tenants.read' are required.");
        }

        if (filter.Page < 1)
        {
            return TenantReviewListResult.BadRequest("Page must be greater than or equal to 1.");
        }

        if (filter.PageSize < 1 || filter.PageSize > MaxPageSize)
        {
            return TenantReviewListResult.BadRequest($"PageSize must be between 1 and {MaxPageSize}.");
        }

        if (filter.Status.HasValue && !Enum.IsDefined(filter.Status.Value))
        {
            return TenantReviewListResult.BadRequest("Invalid tenant status filter.");
        }

        var query = _dbContext.Tenants.AsNoTracking();

        if (filter.Status.HasValue)
        {
            var status = filter.Status.Value;
            query = query.Where(t => t.Status == status);
        }

        if (!string.IsNullOrWhiteSpace(filter.SearchQuery))
        {
            var normalizedSearch = filter.SearchQuery.Trim().ToLowerInvariant();
            query = query.Where(t =>
                t.Slug.ToLower().Contains(normalizedSearch) ||
                t.DisplayName.ToLower().Contains(normalizedSearch));
        }

        var totalCount = await query.CountAsync(cancellationToken);

        var tenants = await query
            .OrderByDescending(t => t.CreatedAtUtc)
            .ThenBy(t => t.Id)
            .Skip((filter.Page - 1) * filter.PageSize)
            .Take(filter.PageSize)
            .Select(t => new
            {
                t.Id,
                t.Slug,
                t.DisplayName,
                t.Status,
                t.CreatedAtUtc,
                t.UpdatedAtUtc,
                t.Version
            })
            .ToListAsync(cancellationToken);

        var tenantIds = tenants.Select(t => t.Id).ToList();

        var membershipCounts = tenantIds.Count == 0
            ? new Dictionary<Guid, (int Active, int Pending)>()
            : (await _dbContext.TenantMemberships
                .AsNoTracking()
                .IgnoreQueryFilters()
                .Where(m => tenantIds.Contains(m.TenantId)
                            && (m.Status == TenantMembershipStatus.Active || m.Status == TenantMembershipStatus.Pending))
                .GroupBy(m => m.TenantId)
                .Select(g => new
                {
                    TenantId = g.Key,
                    Active = g.Count(m => m.Status == TenantMembershipStatus.Active),
                    Pending = g.Count(m => m.Status == TenantMembershipStatus.Pending)
                })
                .ToListAsync(cancellationToken))
                .ToDictionary(x => x.TenantId, x => (x.Active, x.Pending));

        var items = tenants
            .Select(t =>
            {
                membershipCounts.TryGetValue(t.Id, out var counts);
                return new TenantReviewSummary(
                    t.Id,
                    t.Slug,
                    t.DisplayName,
                    t.Status.ToString(),
                    counts.Active,
                    counts.Pending,
                    t.CreatedAtUtc,
                    t.UpdatedAtUtc,
                    t.Version);
            })
            .ToList();

        return TenantReviewListResult.Success(items, totalCount, filter.Page, filter.PageSize);
    }

    /// <inheritdoc />
    public async Task<TenantReviewDetailResult> GetTenantReviewAsync(
        Guid tenantId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (tenantId == Guid.Empty)
        {
            return TenantReviewDetailResult.BadRequest("Tenant ID cannot be empty.");
        }

        var authResult = await _platformGrantResolver.ResolveAsync(
            PermissionCatalog.Platform.TenantsRead,
            cancellationToken);

        if (!authResult.IsAllowed)
        {
            _logger.LogWarning("Platform tenant review detail denied for Tenant {TenantId}. Reason: {Reason}",
                tenantId, authResult.DenialReason);
            return TenantReviewDetailResult.Forbidden("Platform administrator privileges with 'platform.tenants.read' are required.");
        }

        var tenant = await _dbContext.Tenants
            .AsNoTracking()
            .FirstOrDefaultAsync(t => t.Id == tenantId, cancellationToken);

        if (tenant is null)
        {
            return TenantReviewDetailResult.NotFound();
        }

        var recentAudits = await _dbContext.TenantAuditEvents
            .AsNoTracking()
            .Where(a => a.TenantId == tenantId)
            .OrderByDescending(a => a.CreatedAtUtc)
            .Take(MaxAuditHistoryCount)
            .Select(a => new TenantAuditEventSummary(
                a.Id,
                a.ActorUserId,
                a.Action,
                a.PreviousStatus,
                a.NewStatus,
                a.Reason,
                a.CreatedAtUtc))
            .ToListAsync(cancellationToken);

        var detail = new TenantReviewDetail(
            tenant.Id,
            tenant.Slug,
            tenant.DisplayName,
            tenant.Status.ToString(),
            tenant.CreatedAtUtc,
            tenant.UpdatedAtUtc,
            tenant.Version,
            recentAudits);

        return TenantReviewDetailResult.Success(detail);
    }
}

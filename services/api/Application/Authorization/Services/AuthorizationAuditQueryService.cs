namespace MaintenX.Api.Application.Authorization.Services;

using MaintenX.Api.Application.Tenancy.Contracts;
using MaintenX.Api.Domain.Auth;
using MaintenX.Api.Domain.Authorization;
using MaintenX.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

/// <summary>
/// Authoritative server-side audit query service enforcing strict tenant isolation and platform grant authorization.
/// </summary>
public sealed class AuthorizationAuditQueryService : IAuthorizationAuditQueryService
{
    private const int MaxPageSize = 100;

    private readonly MaintenXDbContext _dbContext;
    private readonly ITenantPermissionEvaluator _tenantPermissionEvaluator;
    private readonly IPlatformGrantResolver _platformGrantResolver;
    private readonly ILogger<AuthorizationAuditQueryService> _logger;

    public AuthorizationAuditQueryService(
        MaintenXDbContext dbContext,
        ITenantPermissionEvaluator tenantPermissionEvaluator,
        IPlatformGrantResolver platformGrantResolver,
        ILogger<AuthorizationAuditQueryService> logger)
    {
        _dbContext = dbContext ?? throw new ArgumentNullException(nameof(dbContext));
        _tenantPermissionEvaluator = tenantPermissionEvaluator ?? throw new ArgumentNullException(nameof(tenantPermissionEvaluator));
        _platformGrantResolver = platformGrantResolver ?? throw new ArgumentNullException(nameof(platformGrantResolver));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    /// <inheritdoc />
    public async Task<TenantAuditQueryResult> GetTenantAuditEventsAsync(
        int page = 1,
        int pageSize = 25,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var eval = await _tenantPermissionEvaluator.EvaluateAsync(PermissionCatalog.Tenant.AuditRead, cancellationToken: cancellationToken);
        if (!eval.IsAllowed || !eval.TenantId.HasValue)
        {
            _logger.LogWarning("Tenant audit query denied. Reason: {Reason}", eval.DenialReason);
            return TenantAuditQueryResult.Forbidden(eval.DenialReason ?? "Caller is not authorized to view tenant audit logs.");
        }

        if (page < 1 || pageSize < 1 || pageSize > MaxPageSize)
        {
            return TenantAuditQueryResult.BadRequest($"Page must be >= 1 and PageSize between 1 and {MaxPageSize}.");
        }

        var tenantId = eval.TenantId.Value;
        var query = _dbContext.TenantAuditEvents
            .AsNoTracking()
            .Where(a => a.TenantId == tenantId);

        var totalCount = await query.CountAsync(cancellationToken);
        var items = await query
            .OrderByDescending(a => a.CreatedAtUtc)
            .ThenBy(a => a.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(a => new TenantAuditEventSummary(
                a.Id,
                a.ActorUserId,
                a.Action,
                a.PreviousStatus,
                a.NewStatus,
                a.Reason,
                a.CreatedAtUtc))
            .ToListAsync(cancellationToken);

        return TenantAuditQueryResult.Success(items, totalCount);
    }

    /// <inheritdoc />
    public async Task<PlatformAuditQueryResult> GetPlatformGrantAuditEventsAsync(
        int page = 1,
        int pageSize = 25,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var authResult = await _platformGrantResolver.ResolveAsync(PermissionCatalog.Platform.TenantsRead, cancellationToken);
        if (!authResult.IsAllowed)
        {
            _logger.LogWarning("Platform audit query denied. Reason: {Reason}", authResult.DenialReason);
            return PlatformAuditQueryResult.Forbidden("Platform administrator privileges are required to view platform audit logs.");
        }

        if (page < 1 || pageSize < 1 || pageSize > MaxPageSize)
        {
            return PlatformAuditQueryResult.BadRequest($"Page must be >= 1 and PageSize between 1 and {MaxPageSize}.");
        }

        var query = _dbContext.SecurityAuditEvents
            .AsNoTracking()
            .Where(e => e.EventType == SecurityAuditEventType.PlatformAdministratorBootstrapped
                        || e.EventType == SecurityAuditEventType.PlatformAdministratorRevoked);

        var totalCount = await query.CountAsync(cancellationToken);
        var rawItems = await query
            .OrderByDescending(e => e.CreatedAtUtc)
            .ThenBy(e => e.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken);

        var items = rawItems
            .Select(e => new PlatformSecurityAuditSummary(
                e.Id,
                e.EventType.ToString(),
                e.UserId,
                e.Reason,
                e.ActionTaken,
                e.DetectedLineage,
                e.CreatedAtUtc))
            .ToList();

        return PlatformAuditQueryResult.Success(items, totalCount);
    }
}

namespace MaintenX.Api.Application.WorkOrders.Services;

using System.Data;
using MaintenX.Api.Application.Assets.Contracts;
using MaintenX.Api.Application.Authorization.Services;
using MaintenX.Api.Domain.Authorization;
using MaintenX.Api.Domain.Facilities;
using MaintenX.Api.Domain.Tenants;
using MaintenX.Api.Domain.WorkOrders;
using MaintenX.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

public sealed class SiteAccessEvaluator : ISiteAccessEvaluator
{
    private readonly MaintenXDbContext _dbContext;
    private readonly ITenantPermissionEvaluator _permissionEvaluator;
    private readonly TimeProvider _timeProvider;

    public SiteAccessEvaluator(
        MaintenXDbContext dbContext,
        ITenantPermissionEvaluator permissionEvaluator,
        TimeProvider timeProvider)
    {
        _dbContext = dbContext ?? throw new ArgumentNullException(nameof(dbContext));
        _permissionEvaluator = permissionEvaluator ?? throw new ArgumentNullException(nameof(permissionEvaluator));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
    }

    public static bool HasTenantWideSiteAuthority(TenantMembershipRole role) =>
        role is TenantMembershipRole.Owner or TenantMembershipRole.Administrator;

    public async Task<bool> HasSiteAccessAsync(
        Guid tenantId,
        Guid membershipId,
        TenantMembershipRole role,
        Guid siteId,
        CancellationToken ct = default)
    {
        if (HasTenantWideSiteAuthority(role))
        {
            return true;
        }

        if (role != TenantMembershipRole.Member || membershipId == Guid.Empty || siteId == Guid.Empty)
        {
            return false;
        }

        return await _dbContext.TenantSiteAssignments.AsNoTracking()
            .AnyAsync(a =>
                a.TenantId == tenantId &&
                a.MembershipId == membershipId &&
                a.SiteId == siteId &&
                a.RevokedAtUtc == null, ct);
    }

    public async Task<IReadOnlySet<Guid>?> GetAuthorizedSiteIdsAsync(
        Guid tenantId,
        Guid membershipId,
        TenantMembershipRole role,
        CancellationToken ct = default)
    {
        if (HasTenantWideSiteAuthority(role))
        {
            return null;
        }

        if (role != TenantMembershipRole.Member || membershipId == Guid.Empty)
        {
            return new HashSet<Guid>();
        }

        var ids = await _dbContext.TenantSiteAssignments.AsNoTracking()
            .Where(a => a.TenantId == tenantId && a.MembershipId == membershipId && a.RevokedAtUtc == null)
            .Select(a => a.SiteId)
            .ToListAsync(ct);

        return ids.ToHashSet();
    }

    public async Task<AssetOperationResult<IReadOnlyList<SiteAssignmentResponse>>> ListSiteAssignmentsAsync(
        Guid? membershipId = null,
        Guid? siteId = null,
        CancellationToken ct = default)
    {
        var eval = await _permissionEvaluator.EvaluateAsync(PermissionCatalog.Tenant.SitesAssignmentsManage, cancellationToken: ct);
        if (!eval.IsAllowed || !eval.TenantId.HasValue)
        {
            return AssetOperationResult<IReadOnlyList<SiteAssignmentResponse>>.Forbidden(
                eval.DenialReason ?? "You do not have permission to view site assignments.");
        }

        var q = _dbContext.TenantSiteAssignments.AsNoTracking()
            .Where(a => a.TenantId == eval.TenantId.Value && a.RevokedAtUtc == null);

        if (membershipId.HasValue) q = q.Where(a => a.MembershipId == membershipId.Value);
        if (siteId.HasValue) q = q.Where(a => a.SiteId == siteId.Value);

        var rows = await q.OrderBy(a => a.GrantedAtUtc).ToListAsync(ct);
        var memberships = await _dbContext.TenantMemberships.AsNoTracking()
            .Where(m => m.TenantId == eval.TenantId.Value)
            .ToDictionaryAsync(m => m.Id, m => m.UserId, ct);
        var sites = await _dbContext.Sites.AsNoTracking()
            .Where(s => s.TenantId == eval.TenantId.Value)
            .ToDictionaryAsync(s => s.Id, ct);

        var items = rows.Select(a =>
        {
            memberships.TryGetValue(a.MembershipId, out var userId);
            sites.TryGetValue(a.SiteId, out var site);
            return new SiteAssignmentResponse(
                a.Id, a.TenantId, a.MembershipId, userId, a.SiteId,
                site?.Code ?? string.Empty, site?.Name ?? string.Empty,
                a.GrantedByUserId, a.GrantedAtUtc, a.RevokedAtUtc, a.Version);
        }).ToList();

        return AssetOperationResult<IReadOnlyList<SiteAssignmentResponse>>.Ok(items);
    }

    public async Task<AssetOperationResult<SiteAssignmentResponse>> GrantSiteAssignmentAsync(
        GrantSiteAssignmentRequest request,
        CancellationToken ct = default)
    {
        var eval = await _permissionEvaluator.EvaluateAsync(PermissionCatalog.Tenant.SitesAssignmentsManage, cancellationToken: ct);
        if (!eval.IsAllowed || !eval.TenantId.HasValue || !eval.UserId.HasValue)
        {
            return AssetOperationResult<SiteAssignmentResponse>.Forbidden(
                eval.DenialReason ?? "You do not have permission to manage site assignments.");
        }

        var tenantId = eval.TenantId.Value;
        var actorUserId = eval.UserId.Value;
        var strategy = _dbContext.Database.CreateExecutionStrategy();

        return await strategy.ExecuteAsync(async () =>
        {
            await using var tx = await _dbContext.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
            var membership = await _dbContext.TenantMemberships.AsNoTracking()
                .FirstOrDefaultAsync(m => m.TenantId == tenantId && m.Id == request.MembershipId, ct);
            if (membership is null || !membership.IsActive)
            {
                await tx.RollbackAsync(ct);
                return AssetOperationResult<SiteAssignmentResponse>.NotFound("Active tenant membership was not found.");
            }

            var site = await _dbContext.Sites.AsNoTracking()
                .FirstOrDefaultAsync(s => s.TenantId == tenantId && s.Id == request.SiteId, ct);
            if (site is null)
            {
                await tx.RollbackAsync(ct);
                return AssetOperationResult<SiteAssignmentResponse>.NotFound("Site was not found.");
            }

            if (site.Status != FacilityLifecycleStatus.Active)
            {
                await tx.RollbackAsync(ct);
                return AssetOperationResult<SiteAssignmentResponse>.Conflict("Cannot assign membership to an archived site.", "SITE_ARCHIVED");
            }

            var existing = await _dbContext.TenantSiteAssignments.AsNoTracking()
                .FirstOrDefaultAsync(a =>
                    a.TenantId == tenantId &&
                    a.MembershipId == request.MembershipId &&
                    a.SiteId == request.SiteId &&
                    a.RevokedAtUtc == null, ct);

            if (existing is not null)
            {
                await tx.RollbackAsync(ct);
                return AssetOperationResult<SiteAssignmentResponse>.Ok(new SiteAssignmentResponse(
                    existing.Id, existing.TenantId, existing.MembershipId, membership.UserId, existing.SiteId,
                    site.Code, site.Name, existing.GrantedByUserId, existing.GrantedAtUtc, existing.RevokedAtUtc, existing.Version));
            }

            var now = _timeProvider.GetUtcNow().UtcDateTime;
            var assignment = TenantSiteAssignment.Grant(tenantId, request.MembershipId, request.SiteId, actorUserId, now);
            _dbContext.TenantSiteAssignments.Add(assignment);
            _dbContext.TenantAuditEvents.Add(TenantAuditEvent.Create(
                tenantId, actorUserId, "SiteAssignmentGranted", "None", "Active",
                $"Granted site {site.Id} ({site.Code}) access to membership {membership.Id}", now));

            await _dbContext.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);

            return AssetOperationResult<SiteAssignmentResponse>.Ok(new SiteAssignmentResponse(
                assignment.Id, assignment.TenantId, assignment.MembershipId, membership.UserId, assignment.SiteId,
                site.Code, site.Name, assignment.GrantedByUserId, assignment.GrantedAtUtc, assignment.RevokedAtUtc, assignment.Version));
        });
    }

    public async Task<AssetOperationResult<SiteAssignmentResponse>> RevokeSiteAssignmentAsync(
        Guid assignmentId,
        CancellationToken ct = default)
    {
        var eval = await _permissionEvaluator.EvaluateAsync(PermissionCatalog.Tenant.SitesAssignmentsManage, cancellationToken: ct);
        if (!eval.IsAllowed || !eval.TenantId.HasValue || !eval.UserId.HasValue)
        {
            return AssetOperationResult<SiteAssignmentResponse>.Forbidden(
                eval.DenialReason ?? "You do not have permission to manage site assignments.");
        }

        var tenantId = eval.TenantId.Value;
        var actorUserId = eval.UserId.Value;
        var strategy = _dbContext.Database.CreateExecutionStrategy();

        return await strategy.ExecuteAsync(async () =>
        {
            await using var tx = await _dbContext.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
            var assignment = await _dbContext.TenantSiteAssignments
                .FirstOrDefaultAsync(a => a.TenantId == tenantId && a.Id == assignmentId, ct);
            if (assignment is null)
            {
                await tx.RollbackAsync(ct);
                return AssetOperationResult<SiteAssignmentResponse>.NotFound("Site assignment was not found.");
            }

            var membership = await _dbContext.TenantMemberships.AsNoTracking()
                .FirstOrDefaultAsync(m => m.TenantId == tenantId && m.Id == assignment.MembershipId, ct);
            var site = await _dbContext.Sites.AsNoTracking()
                .FirstOrDefaultAsync(s => s.TenantId == tenantId && s.Id == assignment.SiteId, ct);

            var now = _timeProvider.GetUtcNow().UtcDateTime;
            if (assignment.Revoke(now))
            {
                _dbContext.TenantAuditEvents.Add(TenantAuditEvent.Create(
                    tenantId, actorUserId, "SiteAssignmentRevoked", "Active", "Revoked",
                    $"Revoked site {assignment.SiteId} access from membership {assignment.MembershipId}", now));
                await _dbContext.SaveChangesAsync(ct);
            }

            await tx.CommitAsync(ct);
            return AssetOperationResult<SiteAssignmentResponse>.Ok(new SiteAssignmentResponse(
                assignment.Id, assignment.TenantId, assignment.MembershipId, membership?.UserId ?? Guid.Empty, assignment.SiteId,
                site?.Code ?? string.Empty, site?.Name ?? string.Empty,
                assignment.GrantedByUserId, assignment.GrantedAtUtc, assignment.RevokedAtUtc, assignment.Version));
        });
    }
}

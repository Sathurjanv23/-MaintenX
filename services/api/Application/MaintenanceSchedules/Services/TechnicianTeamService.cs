namespace MaintenX.Api.Application.MaintenanceSchedules.Services;

using MaintenX.Api.Application.Authorization.Services;
using MaintenX.Api.Application.Facilities.Contracts;
using MaintenX.Api.Application.MaintenanceSchedules.Contracts;
using MaintenX.Api.Application.WorkOrders.Services;
using MaintenX.Api.Domain.Authorization;
using MaintenX.Api.Domain.MaintenanceSchedules;
using MaintenX.Api.Domain.Tenants;
using MaintenX.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

public interface ITechnicianTeamService
{
    Task<MaintenanceOperationResult<PagedResult<TechnicianTeamResponse>>> ListTeamsAsync(
        Guid? siteId = null,
        bool includeArchived = false,
        int page = 1,
        int pageSize = 25,
        CancellationToken ct = default);

    Task<MaintenanceOperationResult<TechnicianTeamResponse>> GetTeamAsync(Guid teamId, CancellationToken ct = default);
    Task<MaintenanceOperationResult<TechnicianTeamResponse>> CreateTeamAsync(CreateTechnicianTeamRequest request, CancellationToken ct = default);
    Task<MaintenanceOperationResult<TechnicianTeamResponse>> AddMemberAsync(Guid teamId, AddTechnicianTeamMemberRequest request, CancellationToken ct = default);
    Task<MaintenanceOperationResult<TechnicianTeamResponse>> RemoveMemberAsync(Guid teamId, Guid membershipId, CancellationToken ct = default);
    Task<MaintenanceOperationResult<TechnicianTeamResponse>> ArchiveTeamAsync(Guid teamId, long expectedVersion, CancellationToken ct = default);

    Task<(Guid? AssignedUserId, Guid? AssignedTeamId, string? Warning)> ResolveEligibleDefaultAssigneeAsync(
        Guid tenantId,
        Guid siteId,
        Guid? defaultTeamId,
        Guid? defaultUserId,
        CancellationToken ct = default);
}

public sealed class TechnicianTeamService : ITechnicianTeamService
{
    private readonly MaintenXDbContext _dbContext;
    private readonly ITenantPermissionEvaluator _permissionEvaluator;
    private readonly ISiteAccessEvaluator _siteAccessEvaluator;
    private readonly TimeProvider _timeProvider;

    public TechnicianTeamService(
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

    public async Task<MaintenanceOperationResult<PagedResult<TechnicianTeamResponse>>> ListTeamsAsync(
        Guid? siteId = null,
        bool includeArchived = false,
        int page = 1,
        int pageSize = 25,
        CancellationToken ct = default)
    {
        var eval = await _permissionEvaluator.EvaluateAsync(PermissionCatalog.Tenant.MaintenanceSchedulesRead, cancellationToken: ct);
        if (!eval.IsAllowed || !eval.TenantId.HasValue || !eval.MembershipId.HasValue || !eval.TenantRole.HasValue)
            return MaintenanceOperationResult<PagedResult<TechnicianTeamResponse>>.Forbidden(eval.DenialReason ?? "Forbidden");

        var authorizedSites = await _siteAccessEvaluator.GetAuthorizedSiteIdsAsync(
            eval.TenantId.Value, eval.MembershipId.Value, eval.TenantRole.Value, ct);

        var normPage = page < 1 ? 1 : page;
        var normSize = pageSize < 1 ? 25 : Math.Min(pageSize, 100);

        var q = _dbContext.TechnicianTeams.AsNoTracking()
            .Include(t => t.Members)
            .Where(t => t.TenantId == eval.TenantId.Value);

        if (authorizedSites is not null)
            q = q.Where(t => t.SiteId == null || authorizedSites.Contains(t.SiteId.Value));

        if (siteId.HasValue)
            q = q.Where(t => t.SiteId == siteId.Value || t.SiteId == null);

        if (!includeArchived)
            q = q.Where(t => t.Status == TechnicianTeamStatus.Active);

        var total = await q.CountAsync(ct);
        var items = await q.OrderBy(t => t.Name).ThenBy(t => t.Id)
            .Skip((normPage - 1) * normSize)
            .Take(normSize)
            .ToListAsync(ct);

        return MaintenanceOperationResult<PagedResult<TechnicianTeamResponse>>.Ok(
            new PagedResult<TechnicianTeamResponse>(items.Select(MapTeam).ToList(), normPage, normSize, total));
    }

    public async Task<MaintenanceOperationResult<TechnicianTeamResponse>> GetTeamAsync(Guid teamId, CancellationToken ct = default)
    {
        var eval = await _permissionEvaluator.EvaluateAsync(PermissionCatalog.Tenant.MaintenanceSchedulesRead, cancellationToken: ct);
        if (!eval.IsAllowed || !eval.TenantId.HasValue || !eval.MembershipId.HasValue || !eval.TenantRole.HasValue)
            return MaintenanceOperationResult<TechnicianTeamResponse>.Forbidden(eval.DenialReason ?? "Forbidden");

        var team = await _dbContext.TechnicianTeams.AsNoTracking()
            .Include(t => t.Members)
            .FirstOrDefaultAsync(t => t.TenantId == eval.TenantId.Value && t.Id == teamId, ct);

        if (team is null) return MaintenanceOperationResult<TechnicianTeamResponse>.NotFound("Technician team was not found.");
        if (team.SiteId.HasValue && !await _siteAccessEvaluator.HasSiteAccessAsync(eval.TenantId.Value, eval.MembershipId.Value, eval.TenantRole.Value, team.SiteId.Value, ct))
            return MaintenanceOperationResult<TechnicianTeamResponse>.Forbidden("You do not have site access for this technician team.", "SITE_ACCESS_DENIED");

        return MaintenanceOperationResult<TechnicianTeamResponse>.Ok(MapTeam(team));
    }

    public async Task<MaintenanceOperationResult<TechnicianTeamResponse>> CreateTeamAsync(CreateTechnicianTeamRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var eval = await _permissionEvaluator.EvaluateAsync(PermissionCatalog.Tenant.MaintenanceSchedulesManage, cancellationToken: ct);
        if (!eval.IsAllowed || !eval.TenantId.HasValue || !eval.UserId.HasValue || !eval.MembershipId.HasValue || !eval.TenantRole.HasValue)
            return MaintenanceOperationResult<TechnicianTeamResponse>.Forbidden(eval.DenialReason ?? "Forbidden");

        var tenantId = eval.TenantId.Value;
        if (request.SiteId.HasValue)
        {
            var siteExists = await _dbContext.Sites.AsNoTracking().AnyAsync(s => s.TenantId == tenantId && s.Id == request.SiteId.Value, ct);
            if (!siteExists) return MaintenanceOperationResult<TechnicianTeamResponse>.NotFound("Site was not found.");
            if (!await _siteAccessEvaluator.HasSiteAccessAsync(tenantId, eval.MembershipId.Value, eval.TenantRole.Value, request.SiteId.Value, ct))
                return MaintenanceOperationResult<TechnicianTeamResponse>.Forbidden("You do not have site access for this site.", "SITE_ACCESS_DENIED");
        }

        var now = _timeProvider.GetUtcNow().UtcDateTime;
        TechnicianTeam team;
        try
        {
            team = TechnicianTeam.Create(tenantId, request.Name, request.Description, request.SiteId, now);
        }
        catch (ArgumentException ex)
        {
            return MaintenanceOperationResult<TechnicianTeamResponse>.Validation(ex.Message);
        }

        _dbContext.TechnicianTeams.Add(team);
        _dbContext.TenantAuditEvents.Add(TenantAuditEvent.Create(
            tenantId, eval.UserId.Value, "TechnicianTeamCreated", "None", "Active",
            $"Created technician team {team.Id} ({team.Name})", now));
        await _dbContext.SaveChangesAsync(ct);

        return MaintenanceOperationResult<TechnicianTeamResponse>.Ok(MapTeam(team));
    }

    public async Task<MaintenanceOperationResult<TechnicianTeamResponse>> AddMemberAsync(
        Guid teamId,
        AddTechnicianTeamMemberRequest request,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var eval = await _permissionEvaluator.EvaluateAsync(PermissionCatalog.Tenant.MaintenanceSchedulesManage, cancellationToken: ct);
        if (!eval.IsAllowed || !eval.TenantId.HasValue || !eval.UserId.HasValue || !eval.MembershipId.HasValue || !eval.TenantRole.HasValue)
            return MaintenanceOperationResult<TechnicianTeamResponse>.Forbidden(eval.DenialReason ?? "Forbidden");

        var tenantId = eval.TenantId.Value;
        var team = await _dbContext.TechnicianTeams.Include(t => t.Members)
            .FirstOrDefaultAsync(t => t.TenantId == tenantId && t.Id == teamId, ct);
        if (team is null) return MaintenanceOperationResult<TechnicianTeamResponse>.NotFound("Technician team was not found.");
        if (team.SiteId.HasValue && !await _siteAccessEvaluator.HasSiteAccessAsync(tenantId, eval.MembershipId.Value, eval.TenantRole.Value, team.SiteId.Value, ct))
            return MaintenanceOperationResult<TechnicianTeamResponse>.Forbidden("You do not have site access for this technician team.", "SITE_ACCESS_DENIED");
        if (team.Status == TechnicianTeamStatus.Archived)
            return MaintenanceOperationResult<TechnicianTeamResponse>.Conflict("Cannot add members to an archived team.", "TEAM_ARCHIVED");

        var membership = await _dbContext.TenantMemberships.AsNoTracking()
            .FirstOrDefaultAsync(m => m.TenantId == tenantId && m.Id == request.MembershipId && m.Status == TenantMembershipStatus.Active, ct);
        if (membership is null)
            return MaintenanceOperationResult<TechnicianTeamResponse>.NotFound("Active tenant membership was not found.");

        if (team.SiteId.HasValue && !await _siteAccessEvaluator.HasSiteAccessAsync(tenantId, membership.Id, membership.Role, team.SiteId.Value, ct))
            return MaintenanceOperationResult<TechnicianTeamResponse>.Validation("Member does not have site access for the team's site.", "SITE_ACCESS_REQUIRED");

        if (team.Members.Any(m => m.MembershipId == membership.Id && m.IsActive))
            return MaintenanceOperationResult<TechnicianTeamResponse>.Conflict("Member is already active on this team.", "ALREADY_MEMBER");

        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var member = TechnicianTeamMember.Add(tenantId, team.Id, membership.Id, membership.UserId, request.IsLead, now);
        _dbContext.TechnicianTeamMembers.Add(member);
        _dbContext.TenantAuditEvents.Add(TenantAuditEvent.Create(
            tenantId, eval.UserId.Value, "TechnicianTeamMemberAdded", "None", "Active",
            $"Added membership {membership.Id} to technician team {team.Id}", now));
        await _dbContext.SaveChangesAsync(ct);

        team = await _dbContext.TechnicianTeams.AsNoTracking().Include(t => t.Members)
            .FirstAsync(t => t.TenantId == tenantId && t.Id == teamId, ct);
        return MaintenanceOperationResult<TechnicianTeamResponse>.Ok(MapTeam(team));
    }

    public async Task<MaintenanceOperationResult<TechnicianTeamResponse>> RemoveMemberAsync(
        Guid teamId,
        Guid membershipId,
        CancellationToken ct = default)
    {
        var eval = await _permissionEvaluator.EvaluateAsync(PermissionCatalog.Tenant.MaintenanceSchedulesManage, cancellationToken: ct);
        if (!eval.IsAllowed || !eval.TenantId.HasValue || !eval.UserId.HasValue || !eval.MembershipId.HasValue || !eval.TenantRole.HasValue)
            return MaintenanceOperationResult<TechnicianTeamResponse>.Forbidden(eval.DenialReason ?? "Forbidden");

        var tenantId = eval.TenantId.Value;
        var team = await _dbContext.TechnicianTeams.Include(t => t.Members)
            .FirstOrDefaultAsync(t => t.TenantId == tenantId && t.Id == teamId, ct);
        if (team is null) return MaintenanceOperationResult<TechnicianTeamResponse>.NotFound("Technician team was not found.");
        if (team.SiteId.HasValue && !await _siteAccessEvaluator.HasSiteAccessAsync(tenantId, eval.MembershipId.Value, eval.TenantRole.Value, team.SiteId.Value, ct))
            return MaintenanceOperationResult<TechnicianTeamResponse>.Forbidden("You do not have site access for this technician team.", "SITE_ACCESS_DENIED");

        var active = team.Members.FirstOrDefault(m => m.MembershipId == membershipId && m.IsActive);
        if (active is null) return MaintenanceOperationResult<TechnicianTeamResponse>.NotFound("Active team member was not found.");

        var now = _timeProvider.GetUtcNow().UtcDateTime;
        active.Remove(now);
        _dbContext.TenantAuditEvents.Add(TenantAuditEvent.Create(
            tenantId, eval.UserId.Value, "TechnicianTeamMemberRemoved", "Active", "Removed",
            $"Removed membership {membershipId} from technician team {team.Id}", now));
        await _dbContext.SaveChangesAsync(ct);

        return MaintenanceOperationResult<TechnicianTeamResponse>.Ok(MapTeam(team));
    }

    public async Task<MaintenanceOperationResult<TechnicianTeamResponse>> ArchiveTeamAsync(
        Guid teamId,
        long expectedVersion,
        CancellationToken ct = default)
    {
        var eval = await _permissionEvaluator.EvaluateAsync(PermissionCatalog.Tenant.MaintenanceSchedulesManage, cancellationToken: ct);
        if (!eval.IsAllowed || !eval.TenantId.HasValue || !eval.UserId.HasValue || !eval.MembershipId.HasValue || !eval.TenantRole.HasValue)
            return MaintenanceOperationResult<TechnicianTeamResponse>.Forbidden(eval.DenialReason ?? "Forbidden");

        var tenantId = eval.TenantId.Value;
        var team = await _dbContext.TechnicianTeams.Include(t => t.Members)
            .FirstOrDefaultAsync(t => t.TenantId == tenantId && t.Id == teamId, ct);
        if (team is null) return MaintenanceOperationResult<TechnicianTeamResponse>.NotFound("Technician team was not found.");
        if (team.SiteId.HasValue && !await _siteAccessEvaluator.HasSiteAccessAsync(tenantId, eval.MembershipId.Value, eval.TenantRole.Value, team.SiteId.Value, ct))
            return MaintenanceOperationResult<TechnicianTeamResponse>.Forbidden("You do not have site access for this technician team.", "SITE_ACCESS_DENIED");
        if (team.Version != expectedVersion)
            return MaintenanceOperationResult<TechnicianTeamResponse>.Conflict("Technician team was modified concurrently.", "CONCURRENCY_CONFLICT");

        var now = _timeProvider.GetUtcNow().UtcDateTime;
        if (team.Archive(now))
        {
            _dbContext.TenantAuditEvents.Add(TenantAuditEvent.Create(
                tenantId, eval.UserId.Value, "TechnicianTeamArchived", "Active", "Archived",
                $"Archived technician team {team.Id} ({team.Name})", now));
            await _dbContext.SaveChangesAsync(ct);
        }

        return MaintenanceOperationResult<TechnicianTeamResponse>.Ok(MapTeam(team));
    }

    public async Task<(Guid? AssignedUserId, Guid? AssignedTeamId, string? Warning)> ResolveEligibleDefaultAssigneeAsync(
        Guid tenantId,
        Guid siteId,
        Guid? defaultTeamId,
        Guid? defaultUserId,
        CancellationToken ct = default)
    {
        Guid? resolvedTeamId = null;
        if (defaultTeamId.HasValue)
        {
            var team = await _dbContext.TechnicianTeams.AsNoTracking()
                .Include(t => t.Members)
                .FirstOrDefaultAsync(t => t.TenantId == tenantId && t.Id == defaultTeamId.Value && t.Status == TechnicianTeamStatus.Active, ct);

            if (team is not null && (!team.SiteId.HasValue || team.SiteId.Value == siteId))
            {
                resolvedTeamId = team.Id;
                if (!defaultUserId.HasValue)
                {
                    var candidateIds = team.Members.Where(m => m.IsActive).OrderByDescending(m => m.IsLead).ThenBy(m => m.AddedAtUtc).ToList();
                    foreach (var cand in candidateIds)
                    {
                        var membership = await _dbContext.TenantMemberships.AsNoTracking()
                            .FirstOrDefaultAsync(m => m.TenantId == tenantId && m.Id == cand.MembershipId && m.Status == TenantMembershipStatus.Active, ct);
                        if (membership is not null &&
                            await _siteAccessEvaluator.HasSiteAccessAsync(tenantId, membership.Id, membership.Role, siteId, ct))
                        {
                            return (membership.UserId, resolvedTeamId, null);
                        }
                    }
                }
            }
        }

        if (defaultUserId.HasValue)
        {
            var membership = await _dbContext.TenantMemberships.AsNoTracking()
                .FirstOrDefaultAsync(m => m.TenantId == tenantId && m.UserId == defaultUserId.Value && m.Status == TenantMembershipStatus.Active, ct);

            if (membership is not null &&
                await _siteAccessEvaluator.HasSiteAccessAsync(tenantId, membership.Id, membership.Role, siteId, ct))
            {
                return (membership.UserId, resolvedTeamId, null);
            }

            return (null, resolvedTeamId, "Default assignee is no longer active or authorized for this site; generated work order left unassigned.");
        }

        return (null, resolvedTeamId, null);
    }

    private static TechnicianTeamResponse MapTeam(TechnicianTeam t) => new(
        t.Id, t.TenantId, t.SiteId, t.Name, t.Description, t.Status.ToString(),
        t.CreatedAtUtc, t.UpdatedAtUtc, t.Version,
        t.Members.OrderByDescending(m => m.IsLead).ThenBy(m => m.AddedAtUtc)
            .Select(m => new TechnicianTeamMemberResponse(m.Id, m.MembershipId, m.UserId, m.IsLead, m.IsActive, m.AddedAtUtc, m.RemovedAtUtc))
            .ToList());
}

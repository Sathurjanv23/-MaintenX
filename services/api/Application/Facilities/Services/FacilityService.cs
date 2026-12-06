namespace MaintenX.Api.Application.Facilities.Services;

using System.Data;
using MaintenX.Api.Application.Authorization.Contracts;
using MaintenX.Api.Application.Authorization.Services;
using MaintenX.Api.Application.Facilities.Contracts;
using MaintenX.Api.Application.WorkOrders.Services;
using MaintenX.Api.Domain.Assets;
using MaintenX.Api.Domain.Authorization;
using MaintenX.Api.Domain.Facilities;
using MaintenX.Api.Domain.Tenants;
using MaintenX.Api.Domain.WorkOrders;
using MaintenX.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

public sealed class FacilityService : IFacilityService
{
    private const int MaxHierarchyNodes = 1000;

    private readonly MaintenXDbContext _dbContext;
    private readonly ITenantPermissionEvaluator _permissionEvaluator;
    private readonly ISiteAccessEvaluator _siteAccessEvaluator;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<FacilityService> _logger;

    public FacilityService(
        MaintenXDbContext dbContext,
        ITenantPermissionEvaluator permissionEvaluator,
        ISiteAccessEvaluator siteAccessEvaluator,
        TimeProvider timeProvider,
        ILogger<FacilityService> logger)
    {
        _dbContext = dbContext ?? throw new ArgumentNullException(nameof(dbContext));
        _permissionEvaluator = permissionEvaluator ?? throw new ArgumentNullException(nameof(permissionEvaluator));
        _siteAccessEvaluator = siteAccessEvaluator ?? throw new ArgumentNullException(nameof(siteAccessEvaluator));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    private sealed record FacilityAuthContext(
        Guid TenantId,
        Guid ActorUserId,
        Guid MembershipId,
        TenantMembershipRole TenantRole);

    private async Task<(bool Allowed, Guid TenantId, Guid ActorUserId, FacilityAuthContext Context, FacilityOperationResult<T>? Error)> AuthorizeAsync<T>(
        PermissionKey requiredPermission,
        CancellationToken ct)
    {
        var eval = await _permissionEvaluator.EvaluateAsync(requiredPermission, cancellationToken: ct);
        if (!eval.IsAllowed || !eval.TenantId.HasValue || !eval.UserId.HasValue || !eval.MembershipId.HasValue || !eval.TenantRole.HasValue)
        {
            return (false, Guid.Empty, Guid.Empty, default!, FacilityOperationResult<T>.Forbidden(
                eval.DenialReason ?? "You do not have permission to perform this facility operation."));
        }

        var ctx = new FacilityAuthContext(eval.TenantId.Value, eval.UserId.Value, eval.MembershipId.Value, eval.TenantRole.Value);
        return (true, eval.TenantId.Value, eval.UserId.Value, ctx, null);
    }

    private Task<bool> HasSiteAccessAsync(FacilityAuthContext ctx, Guid siteId, CancellationToken ct) =>
        _siteAccessEvaluator.HasSiteAccessAsync(ctx.TenantId, ctx.MembershipId, ctx.TenantRole, siteId, ct);

    private Task<IReadOnlySet<Guid>?> GetAuthorizedSiteIdsAsync(FacilityAuthContext ctx, CancellationToken ct) =>
        _siteAccessEvaluator.GetAuthorizedSiteIdsAsync(ctx.TenantId, ctx.MembershipId, ctx.TenantRole, ct);

    private async Task AcquireTenantFacilityLockAsync(Guid tenantId, CancellationToken ct)
    {
        var lockKey = BitConverter.ToInt64(tenantId.ToByteArray(), 0) ^ 0x5A4B3C2D1E0FL;
        await _dbContext.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock({lockKey});", ct);
    }

    private static (int Page, int PageSize) NormalizePaging(FacilityQueryParameters query)
    {
        var page = query.Page < 1 ? 1 : query.Page;
        var pageSize = query.PageSize < 1 ? 25 : Math.Min(query.PageSize, 100);
        return (page, pageSize);
    }

    // =========================================================================
    // SITES
    // =========================================================================

    public async Task<FacilityOperationResult<PagedResult<SiteResponse>>> ListSitesAsync(
        FacilityQueryParameters query,
        CancellationToken ct = default)
    {
        var auth = await AuthorizeAsync<PagedResult<SiteResponse>>(PermissionCatalog.Tenant.FacilitiesRead, ct);
        if (!auth.Allowed) return auth.Error!;

        var (page, pageSize) = NormalizePaging(query);
        var authorizedSites = await GetAuthorizedSiteIdsAsync(auth.Context, ct);
        if (authorizedSites is not null && authorizedSites.Count == 0)
        {
            return FacilityOperationResult<PagedResult<SiteResponse>>.Ok(
                new PagedResult<SiteResponse>(Array.Empty<SiteResponse>(), page, pageSize, 0));
        }

        var q = _dbContext.Sites.AsNoTracking().Where(s => s.TenantId == auth.TenantId);
        if (authorizedSites is not null)
        {
            q = q.Where(s => authorizedSites.Contains(s.Id));
        }

        if (query.Status.HasValue)
        {
            q = q.Where(s => s.Status == query.Status.Value);
        }

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var term = query.Search.Trim().ToLowerInvariant();
            q = q.Where(s => s.Name.ToLower().Contains(term) || s.Code.ToLower().Contains(term));
        }

        q = (query.SortBy?.ToLowerInvariant(), query.SortDescending) switch
        {
            ("code", true) => q.OrderByDescending(s => s.Code).ThenBy(s => s.Id),
            ("code", false) => q.OrderBy(s => s.Code).ThenBy(s => s.Id),
            ("name", true) => q.OrderByDescending(s => s.Name).ThenBy(s => s.Id),
            _ => q.OrderBy(s => s.Name).ThenBy(s => s.Id)
        };

        var total = await q.CountAsync(ct);
        var items = await q.Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct);

        return FacilityOperationResult<PagedResult<SiteResponse>>.Ok(
            new PagedResult<SiteResponse>(items.Select(MapSite).ToList(), page, pageSize, total));
    }

    public async Task<FacilityOperationResult<SiteResponse>> GetSiteAsync(Guid siteId, CancellationToken ct = default)
    {
        var auth = await AuthorizeAsync<SiteResponse>(PermissionCatalog.Tenant.FacilitiesRead, ct);
        if (!auth.Allowed) return auth.Error!;

        var site = await _dbContext.Sites.AsNoTracking()
            .FirstOrDefaultAsync(s => s.TenantId == auth.TenantId && s.Id == siteId, ct);

        if (site is null)
            return FacilityOperationResult<SiteResponse>.NotFound("Site was not found.");

        if (!await HasSiteAccessAsync(auth.Context, site.Id, ct))
            return FacilityOperationResult<SiteResponse>.Forbidden("You do not have site access for this site.", "SITE_ACCESS_DENIED");

        return FacilityOperationResult<SiteResponse>.Ok(MapSite(site));
    }

    public async Task<FacilityOperationResult<SiteHierarchyResponse>> GetSiteHierarchyAsync(
        Guid siteId,
        bool includeArchived = false,
        CancellationToken ct = default)
    {
        var auth = await AuthorizeAsync<SiteHierarchyResponse>(PermissionCatalog.Tenant.FacilitiesRead, ct);
        if (!auth.Allowed) return auth.Error!;

        var site = await _dbContext.Sites.AsNoTracking()
            .FirstOrDefaultAsync(s => s.TenantId == auth.TenantId && s.Id == siteId, ct);

        if (site is null)
        {
            return FacilityOperationResult<SiteHierarchyResponse>.NotFound("Site was not found.");
        }

        if (!await HasSiteAccessAsync(auth.Context, site.Id, ct))
        {
            return FacilityOperationResult<SiteHierarchyResponse>.Forbidden("You do not have site access for this site.", "SITE_ACCESS_DENIED");
        }

        var buildingsQuery = _dbContext.Buildings.AsNoTracking()
            .Where(b => b.TenantId == auth.TenantId && b.SiteId == siteId);
        var floorsQuery = _dbContext.Floors.AsNoTracking()
            .Where(f => f.TenantId == auth.TenantId && f.SiteId == siteId);
        var unitsQuery = _dbContext.FacilityUnits.AsNoTracking()
            .Where(u => u.TenantId == auth.TenantId && u.SiteId == siteId);

        if (!includeArchived)
        {
            buildingsQuery = buildingsQuery.Where(b => b.Status == FacilityLifecycleStatus.Active);
            floorsQuery = floorsQuery.Where(f => f.Status == FacilityLifecycleStatus.Active);
            unitsQuery = unitsQuery.Where(u => u.Status == FacilityLifecycleStatus.Active);
        }

        var buildings = await buildingsQuery.OrderBy(b => b.Code).Take(MaxHierarchyNodes).ToListAsync(ct);
        var floors = await floorsQuery.OrderBy(f => f.FloorNumber).ThenBy(f => f.Code).Take(MaxHierarchyNodes).ToListAsync(ct);
        var units = await unitsQuery.OrderBy(u => u.Code).Take(MaxHierarchyNodes).ToListAsync(ct);

        var unitsByFloor = units.GroupBy(u => u.FloorId).ToDictionary(g => g.Key, g => g.Select(MapUnit).ToList());
        var floorsByBuilding = floors.GroupBy(f => f.BuildingId).ToDictionary(
            g => g.Key,
            g => g.Select(f => new FloorHierarchyNode(
                MapFloor(f),
                unitsByFloor.TryGetValue(f.Id, out var uList) ? uList : [])).ToList());

        var buildingNodes = buildings.Select(b => new BuildingHierarchyNode(
            MapBuilding(b),
            floorsByBuilding.TryGetValue(b.Id, out var fList) ? fList : [])).ToList();

        return FacilityOperationResult<SiteHierarchyResponse>.Ok(new SiteHierarchyResponse(MapSite(site), buildingNodes));
    }

    public async Task<FacilityOperationResult<SiteResponse>> CreateSiteAsync(CreateSiteRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var auth = await AuthorizeAsync<SiteResponse>(PermissionCatalog.Tenant.FacilitiesManage, ct);
        if (!auth.Allowed) return auth.Error!;
        if (auth.Context.TenantRole == TenantMembershipRole.Member)
        {
            return FacilityOperationResult<SiteResponse>.Forbidden("Site-scoped members cannot create top-level sites.", "SITE_ACCESS_DENIED");
        }

        var now = _timeProvider.GetUtcNow().UtcDateTime;
        Site site;
        try
        {
            site = Site.Create(
                auth.TenantId,
                request.Code,
                request.Name,
                request.Description,
                request.AddressLine1,
                request.City,
                request.StateProvince,
                request.PostalCode,
                request.Country,
                request.TimeZoneId,
                request.ContactName,
                request.ContactEmail,
                request.ContactPhone,
                now);
        }
        catch (ArgumentException ex)
        {
            return FacilityOperationResult<SiteResponse>.BadRequest(ex.Message);
        }

        return await ExecuteMutationAsync(auth.TenantId, async () =>
        {
            var dup = await _dbContext.Sites.AsNoTracking()
                .AnyAsync(s => s.TenantId == auth.TenantId && s.Code == site.Code, ct);
            if (dup)
            {
                return FacilityOperationResult<SiteResponse>.Conflict($"Site code '{site.Code}' already exists.", "DUPLICATE_CODE");
            }

            _dbContext.Sites.Add(site);
            _dbContext.TenantAuditEvents.Add(TenantAuditEvent.Create(
                auth.TenantId, auth.ActorUserId, "SiteCreated", "None", FacilityLifecycleStatus.Active.ToString(),
                $"Created site {site.Id} ({site.Code}) v{site.Version}", now));

            await _dbContext.SaveChangesAsync(ct);
            return FacilityOperationResult<SiteResponse>.Created(MapSite(site));
        }, ct);
    }

    public async Task<FacilityOperationResult<SiteResponse>> UpdateSiteAsync(Guid siteId, UpdateSiteRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var auth = await AuthorizeAsync<SiteResponse>(PermissionCatalog.Tenant.FacilitiesManage, ct);
        if (!auth.Allowed) return auth.Error!;
        if (auth.Context.TenantRole == TenantMembershipRole.Member)
        {
            return FacilityOperationResult<SiteResponse>.Forbidden("Site-scoped members cannot create top-level sites.", "SITE_ACCESS_DENIED");
        }

        return await ExecuteMutationAsync(auth.TenantId, async () =>
        {
            var site = await _dbContext.Sites.FirstOrDefaultAsync(s => s.TenantId == auth.TenantId && s.Id == siteId, ct);
            if (site is null) return FacilityOperationResult<SiteResponse>.NotFound("Site was not found.");
            if (!await HasSiteAccessAsync(auth.Context, site.Id, ct))
                return FacilityOperationResult<SiteResponse>.Forbidden("You do not have site access for this site.", "SITE_ACCESS_DENIED");
            if (site.Version != request.ExpectedVersion)
                return FacilityOperationResult<SiteResponse>.Conflict("Site was modified concurrently.", "CONCURRENCY_CONFLICT");

            var now = _timeProvider.GetUtcNow().UtcDateTime;
            bool changed;
            try
            {
                changed = site.UpdateMetadata(
                    request.Name, request.Description, request.AddressLine1, request.City,
                    request.StateProvince, request.PostalCode, request.Country, request.TimeZoneId,
                    request.ContactName, request.ContactEmail, request.ContactPhone, now);
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
            {
                return ex is InvalidOperationException
                    ? FacilityOperationResult<SiteResponse>.Conflict(ex.Message, "INVALID_LIFECYCLE_STATE")
                    : FacilityOperationResult<SiteResponse>.BadRequest(ex.Message);
            }

            if (!changed) return FacilityOperationResult<SiteResponse>.Ok(MapSite(site));

            _dbContext.TenantAuditEvents.Add(TenantAuditEvent.Create(
                auth.TenantId, auth.ActorUserId, "SiteUpdated", site.Status.ToString(), site.Status.ToString(),
                $"Updated site {site.Id} ({site.Code}) v{site.Version}", now));

            await _dbContext.SaveChangesAsync(ct);
            return FacilityOperationResult<SiteResponse>.Ok(MapSite(site));
        }, ct);
    }

    public async Task<FacilityOperationResult<SiteResponse>> ArchiveSiteAsync(Guid siteId, long expectedVersion, CancellationToken ct = default)
    {
        var auth = await AuthorizeAsync<SiteResponse>(PermissionCatalog.Tenant.FacilitiesManage, ct);
        if (!auth.Allowed) return auth.Error!;
        if (auth.Context.TenantRole == TenantMembershipRole.Member)
        {
            return FacilityOperationResult<SiteResponse>.Forbidden("Site-scoped members cannot create top-level sites.", "SITE_ACCESS_DENIED");
        }

        return await ExecuteMutationAsync(auth.TenantId, async () =>
        {
            var site = await _dbContext.Sites.FirstOrDefaultAsync(s => s.TenantId == auth.TenantId && s.Id == siteId, ct);
            if (site is null) return FacilityOperationResult<SiteResponse>.NotFound("Site was not found.");
            if (!await HasSiteAccessAsync(auth.Context, site.Id, ct))
                return FacilityOperationResult<SiteResponse>.Forbidden("You do not have site access for this site.", "SITE_ACCESS_DENIED");
            if (site.Version != expectedVersion)
                return FacilityOperationResult<SiteResponse>.Conflict("Site was modified concurrently.", "CONCURRENCY_CONFLICT");

            var hasActiveBuildings = await _dbContext.Buildings.AsNoTracking()
                .AnyAsync(b => b.TenantId == auth.TenantId && b.SiteId == siteId && b.Status == FacilityLifecycleStatus.Active, ct);
            if (hasActiveBuildings)
                return FacilityOperationResult<SiteResponse>.Conflict("Cannot archive a site that still has active buildings.", "ACTIVE_CHILDREN_EXIST");

            var hasActiveAssets = await _dbContext.Assets.AsNoTracking()
                .AnyAsync(a => a.TenantId == auth.TenantId && a.SiteId == siteId && a.Status != AssetStatus.Archived, ct);
            if (hasActiveAssets)
                return FacilityOperationResult<SiteResponse>.Conflict("Cannot archive a site that still has non-archived assets.", "ACTIVE_ASSETS_EXIST");

            var hasActiveWorkOrders = await _dbContext.WorkOrders.AsNoTracking()
                .AnyAsync(w => w.TenantId == auth.TenantId && w.SiteId == siteId && w.Status != WorkOrderStatus.Closed && w.Status != WorkOrderStatus.Cancelled, ct);
            if (hasActiveWorkOrders)
                return FacilityOperationResult<SiteResponse>.Conflict("Cannot archive a site that still has active work orders.", "ACTIVE_WORK_ORDERS_EXIST");

            var now = _timeProvider.GetUtcNow().UtcDateTime;
            if (!site.Archive(now)) return FacilityOperationResult<SiteResponse>.Ok(MapSite(site));

            _dbContext.TenantAuditEvents.Add(TenantAuditEvent.Create(
                auth.TenantId, auth.ActorUserId, "SiteArchived", FacilityLifecycleStatus.Active.ToString(), FacilityLifecycleStatus.Archived.ToString(),
                $"Archived site {site.Id} ({site.Code}) v{site.Version}", now));

            await _dbContext.SaveChangesAsync(ct);
            return FacilityOperationResult<SiteResponse>.Ok(MapSite(site));
        }, ct);
    }

    public async Task<FacilityOperationResult<SiteResponse>> RestoreSiteAsync(Guid siteId, long expectedVersion, CancellationToken ct = default)
    {
        var auth = await AuthorizeAsync<SiteResponse>(PermissionCatalog.Tenant.FacilitiesManage, ct);
        if (!auth.Allowed) return auth.Error!;
        if (auth.Context.TenantRole == TenantMembershipRole.Member)
        {
            return FacilityOperationResult<SiteResponse>.Forbidden("Site-scoped members cannot create top-level sites.", "SITE_ACCESS_DENIED");
        }

        return await ExecuteMutationAsync(auth.TenantId, async () =>
        {
            var site = await _dbContext.Sites.FirstOrDefaultAsync(s => s.TenantId == auth.TenantId && s.Id == siteId, ct);
            if (site is null) return FacilityOperationResult<SiteResponse>.NotFound("Site was not found.");
            if (!await HasSiteAccessAsync(auth.Context, site.Id, ct))
                return FacilityOperationResult<SiteResponse>.Forbidden("You do not have site access for this site.", "SITE_ACCESS_DENIED");
            if (site.Version != expectedVersion)
                return FacilityOperationResult<SiteResponse>.Conflict("Site was modified concurrently.", "CONCURRENCY_CONFLICT");

            var now = _timeProvider.GetUtcNow().UtcDateTime;
            if (!site.Restore(now)) return FacilityOperationResult<SiteResponse>.Ok(MapSite(site));

            _dbContext.TenantAuditEvents.Add(TenantAuditEvent.Create(
                auth.TenantId, auth.ActorUserId, "SiteRestored", FacilityLifecycleStatus.Archived.ToString(), FacilityLifecycleStatus.Active.ToString(),
                $"Restored site {site.Id} ({site.Code}) v{site.Version}", now));

            await _dbContext.SaveChangesAsync(ct);
            return FacilityOperationResult<SiteResponse>.Ok(MapSite(site));
        }, ct);
    }

    // =========================================================================
    // BUILDINGS
    // =========================================================================

    public async Task<FacilityOperationResult<PagedResult<BuildingResponse>>> ListBuildingsAsync(FacilityQueryParameters query, CancellationToken ct = default)
    {
        var auth = await AuthorizeAsync<PagedResult<BuildingResponse>>(PermissionCatalog.Tenant.FacilitiesRead, ct);
        if (!auth.Allowed) return auth.Error!;

        var (page, pageSize) = NormalizePaging(query);
        var authorizedSites = await GetAuthorizedSiteIdsAsync(auth.Context, ct);
        if (authorizedSites is not null && authorizedSites.Count == 0)
        {
            return FacilityOperationResult<PagedResult<BuildingResponse>>.Ok(
                new PagedResult<BuildingResponse>(Array.Empty<BuildingResponse>(), page, pageSize, 0));
        }

        var q = _dbContext.Buildings.AsNoTracking().Where(b => b.TenantId == auth.TenantId);
        if (authorizedSites is not null) q = q.Where(b => authorizedSites.Contains(b.SiteId));
        if (query.ParentId.HasValue) q = q.Where(b => b.SiteId == query.ParentId.Value);
        if (query.Status.HasValue) q = q.Where(b => b.Status == query.Status.Value);
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var term = query.Search.Trim().ToLowerInvariant();
            q = q.Where(b => b.Name.ToLower().Contains(term) || b.Code.ToLower().Contains(term));
        }

        q = query.SortDescending ? q.OrderByDescending(b => b.Code).ThenBy(b => b.Id) : q.OrderBy(b => b.Code).ThenBy(b => b.Id);
        var total = await q.CountAsync(ct);
        var items = await q.Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct);
        return FacilityOperationResult<PagedResult<BuildingResponse>>.Ok(
            new PagedResult<BuildingResponse>(items.Select(MapBuilding).ToList(), page, pageSize, total));
    }

    public async Task<FacilityOperationResult<BuildingResponse>> GetBuildingAsync(Guid buildingId, CancellationToken ct = default)
    {
        var auth = await AuthorizeAsync<BuildingResponse>(PermissionCatalog.Tenant.FacilitiesRead, ct);
        if (!auth.Allowed) return auth.Error!;

        var building = await _dbContext.Buildings.AsNoTracking()
            .FirstOrDefaultAsync(b => b.TenantId == auth.TenantId && b.Id == buildingId, ct);

        if (building is null)
            return FacilityOperationResult<BuildingResponse>.NotFound("Building was not found.");

        if (!await HasSiteAccessAsync(auth.Context, building.SiteId, ct))
            return FacilityOperationResult<BuildingResponse>.Forbidden("You do not have site access for this building.", "SITE_ACCESS_DENIED");

        return FacilityOperationResult<BuildingResponse>.Ok(MapBuilding(building));
    }

    public async Task<FacilityOperationResult<BuildingResponse>> CreateBuildingAsync(CreateBuildingRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var auth = await AuthorizeAsync<BuildingResponse>(PermissionCatalog.Tenant.FacilitiesManage, ct);
        if (!auth.Allowed) return auth.Error!;

        return await ExecuteMutationAsync(auth.TenantId, async () =>
        {
            var site = await _dbContext.Sites.AsNoTracking().FirstOrDefaultAsync(s => s.TenantId == auth.TenantId && s.Id == request.SiteId, ct);
            if (site is null) return FacilityOperationResult<BuildingResponse>.NotFound("Parent site was not found.");
            if (!await HasSiteAccessAsync(auth.Context, site.Id, ct))
                return FacilityOperationResult<BuildingResponse>.Forbidden("You do not have site access for this site.", "SITE_ACCESS_DENIED");
            if (site.Status != FacilityLifecycleStatus.Active)
                return FacilityOperationResult<BuildingResponse>.Conflict("Cannot create a building under an archived site.", "PARENT_ARCHIVED");

            var now = _timeProvider.GetUtcNow().UtcDateTime;
            Building building;
            try
            {
                building = Building.Create(site, request.Code, request.Name, request.Description, now);
            }
            catch (ArgumentException ex)
            {
                return FacilityOperationResult<BuildingResponse>.BadRequest(ex.Message);
            }

            var dup = await _dbContext.Buildings.AsNoTracking()
                .AnyAsync(b => b.TenantId == auth.TenantId && b.SiteId == site.Id && b.Code == building.Code, ct);
            if (dup)
                return FacilityOperationResult<BuildingResponse>.Conflict($"Building code '{building.Code}' already exists in this site.", "DUPLICATE_CODE");

            _dbContext.Buildings.Add(building);
            _dbContext.TenantAuditEvents.Add(TenantAuditEvent.Create(
                auth.TenantId, auth.ActorUserId, "BuildingCreated", "None", FacilityLifecycleStatus.Active.ToString(),
                $"Created building {building.Id} ({building.Code}) in site {site.Id} v{building.Version}", now));

            await _dbContext.SaveChangesAsync(ct);
            return FacilityOperationResult<BuildingResponse>.Created(MapBuilding(building));
        }, ct);
    }

    public async Task<FacilityOperationResult<BuildingResponse>> UpdateBuildingAsync(Guid buildingId, UpdateBuildingRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var auth = await AuthorizeAsync<BuildingResponse>(PermissionCatalog.Tenant.FacilitiesManage, ct);
        if (!auth.Allowed) return auth.Error!;

        return await ExecuteMutationAsync(auth.TenantId, async () =>
        {
            var building = await _dbContext.Buildings.FirstOrDefaultAsync(b => b.TenantId == auth.TenantId && b.Id == buildingId, ct);
            if (building is null) return FacilityOperationResult<BuildingResponse>.NotFound("Building was not found.");
            if (!await HasSiteAccessAsync(auth.Context, building.SiteId, ct))
                return FacilityOperationResult<BuildingResponse>.Forbidden("You do not have site access for this building.", "SITE_ACCESS_DENIED");
            if (building.Version != request.ExpectedVersion)
                return FacilityOperationResult<BuildingResponse>.Conflict("Building was modified concurrently.", "CONCURRENCY_CONFLICT");

            var now = _timeProvider.GetUtcNow().UtcDateTime;
            bool changed;
            try
            {
                changed = building.UpdateMetadata(request.Name, request.Description, now);
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
            {
                return ex is InvalidOperationException
                    ? FacilityOperationResult<BuildingResponse>.Conflict(ex.Message, "INVALID_LIFECYCLE_STATE")
                    : FacilityOperationResult<BuildingResponse>.BadRequest(ex.Message);
            }

            if (!changed) return FacilityOperationResult<BuildingResponse>.Ok(MapBuilding(building));

            _dbContext.TenantAuditEvents.Add(TenantAuditEvent.Create(
                auth.TenantId, auth.ActorUserId, "BuildingUpdated", building.Status.ToString(), building.Status.ToString(),
                $"Updated building {building.Id} ({building.Code}) v{building.Version}", now));

            await _dbContext.SaveChangesAsync(ct);
            return FacilityOperationResult<BuildingResponse>.Ok(MapBuilding(building));
        }, ct);
    }

    public async Task<FacilityOperationResult<BuildingResponse>> ArchiveBuildingAsync(Guid buildingId, long expectedVersion, CancellationToken ct = default)
    {
        var auth = await AuthorizeAsync<BuildingResponse>(PermissionCatalog.Tenant.FacilitiesManage, ct);
        if (!auth.Allowed) return auth.Error!;

        return await ExecuteMutationAsync(auth.TenantId, async () =>
        {
            var building = await _dbContext.Buildings.FirstOrDefaultAsync(b => b.TenantId == auth.TenantId && b.Id == buildingId, ct);
            if (building is null) return FacilityOperationResult<BuildingResponse>.NotFound("Building was not found.");
            if (!await HasSiteAccessAsync(auth.Context, building.SiteId, ct))
                return FacilityOperationResult<BuildingResponse>.Forbidden("You do not have site access for this building.", "SITE_ACCESS_DENIED");
            if (building.Version != expectedVersion)
                return FacilityOperationResult<BuildingResponse>.Conflict("Building was modified concurrently.", "CONCURRENCY_CONFLICT");

            var hasActiveFloors = await _dbContext.Floors.AsNoTracking()
                .AnyAsync(f => f.TenantId == auth.TenantId && f.BuildingId == buildingId && f.Status == FacilityLifecycleStatus.Active, ct);
            if (hasActiveFloors)
                return FacilityOperationResult<BuildingResponse>.Conflict("Cannot archive a building that still has active floors.", "ACTIVE_CHILDREN_EXIST");

            var hasActiveAssets = await _dbContext.Assets.AsNoTracking()
                .AnyAsync(a => a.TenantId == auth.TenantId && a.BuildingId == buildingId && a.Status != AssetStatus.Archived, ct);
            if (hasActiveAssets)
                return FacilityOperationResult<BuildingResponse>.Conflict("Cannot archive a building that still has non-archived assets.", "ACTIVE_ASSETS_EXIST");

            var hasActiveWorkOrders = await _dbContext.WorkOrders.AsNoTracking()
                .AnyAsync(w => w.TenantId == auth.TenantId && w.BuildingId == buildingId && w.Status != WorkOrderStatus.Closed && w.Status != WorkOrderStatus.Cancelled, ct);
            if (hasActiveWorkOrders)
                return FacilityOperationResult<BuildingResponse>.Conflict("Cannot archive a building that still has active work orders.", "ACTIVE_WORK_ORDERS_EXIST");

            var now = _timeProvider.GetUtcNow().UtcDateTime;
            if (!building.Archive(now)) return FacilityOperationResult<BuildingResponse>.Ok(MapBuilding(building));

            _dbContext.TenantAuditEvents.Add(TenantAuditEvent.Create(
                auth.TenantId, auth.ActorUserId, "BuildingArchived", FacilityLifecycleStatus.Active.ToString(), FacilityLifecycleStatus.Archived.ToString(),
                $"Archived building {building.Id} ({building.Code}) v{building.Version}", now));

            await _dbContext.SaveChangesAsync(ct);
            return FacilityOperationResult<BuildingResponse>.Ok(MapBuilding(building));
        }, ct);
    }

    public async Task<FacilityOperationResult<BuildingResponse>> RestoreBuildingAsync(Guid buildingId, long expectedVersion, CancellationToken ct = default)
    {
        var auth = await AuthorizeAsync<BuildingResponse>(PermissionCatalog.Tenant.FacilitiesManage, ct);
        if (!auth.Allowed) return auth.Error!;

        return await ExecuteMutationAsync(auth.TenantId, async () =>
        {
            var building = await _dbContext.Buildings.FirstOrDefaultAsync(b => b.TenantId == auth.TenantId && b.Id == buildingId, ct);
            if (building is null) return FacilityOperationResult<BuildingResponse>.NotFound("Building was not found.");
            if (!await HasSiteAccessAsync(auth.Context, building.SiteId, ct))
                return FacilityOperationResult<BuildingResponse>.Forbidden("You do not have site access for this building.", "SITE_ACCESS_DENIED");
            if (building.Version != expectedVersion)
                return FacilityOperationResult<BuildingResponse>.Conflict("Building was modified concurrently.", "CONCURRENCY_CONFLICT");

            var site = await _dbContext.Sites.AsNoTracking().FirstOrDefaultAsync(s => s.TenantId == auth.TenantId && s.Id == building.SiteId, ct);
            if (site is null || site.Status != FacilityLifecycleStatus.Active)
                return FacilityOperationResult<BuildingResponse>.Conflict("Cannot restore building while parent site is archived.", "PARENT_ARCHIVED");

            var now = _timeProvider.GetUtcNow().UtcDateTime;
            if (!building.Restore(site, now)) return FacilityOperationResult<BuildingResponse>.Ok(MapBuilding(building));

            _dbContext.TenantAuditEvents.Add(TenantAuditEvent.Create(
                auth.TenantId, auth.ActorUserId, "BuildingRestored", FacilityLifecycleStatus.Archived.ToString(), FacilityLifecycleStatus.Active.ToString(),
                $"Restored building {building.Id} ({building.Code}) v{building.Version}", now));

            await _dbContext.SaveChangesAsync(ct);
            return FacilityOperationResult<BuildingResponse>.Ok(MapBuilding(building));
        }, ct);
    }

    // =========================================================================
    // FLOORS
    // =========================================================================

    public async Task<FacilityOperationResult<PagedResult<FloorResponse>>> ListFloorsAsync(FacilityQueryParameters query, CancellationToken ct = default)
    {
        var auth = await AuthorizeAsync<PagedResult<FloorResponse>>(PermissionCatalog.Tenant.FacilitiesRead, ct);
        if (!auth.Allowed) return auth.Error!;

        var (page, pageSize) = NormalizePaging(query);
        var authorizedSites = await GetAuthorizedSiteIdsAsync(auth.Context, ct);
        if (authorizedSites is not null && authorizedSites.Count == 0)
        {
            return FacilityOperationResult<PagedResult<FloorResponse>>.Ok(
                new PagedResult<FloorResponse>(Array.Empty<FloorResponse>(), page, pageSize, 0));
        }

        var q = _dbContext.Floors.AsNoTracking().Where(f => f.TenantId == auth.TenantId);
        if (authorizedSites is not null) q = q.Where(f => authorizedSites.Contains(f.SiteId));
        if (query.ParentId.HasValue) q = q.Where(f => f.BuildingId == query.ParentId.Value);
        if (query.Status.HasValue) q = q.Where(f => f.Status == query.Status.Value);
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var term = query.Search.Trim().ToLowerInvariant();
            q = q.Where(f => f.Name.ToLower().Contains(term) || f.Code.ToLower().Contains(term));
        }

        q = query.SortDescending
            ? q.OrderByDescending(f => f.FloorNumber).ThenBy(f => f.Id)
            : q.OrderBy(f => f.FloorNumber).ThenBy(f => f.Id);

        var total = await q.CountAsync(ct);
        var items = await q.Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct);
        return FacilityOperationResult<PagedResult<FloorResponse>>.Ok(
            new PagedResult<FloorResponse>(items.Select(MapFloor).ToList(), page, pageSize, total));
    }

    public async Task<FacilityOperationResult<FloorResponse>> GetFloorAsync(Guid floorId, CancellationToken ct = default)
    {
        var auth = await AuthorizeAsync<FloorResponse>(PermissionCatalog.Tenant.FacilitiesRead, ct);
        if (!auth.Allowed) return auth.Error!;

        var floor = await _dbContext.Floors.AsNoTracking()
            .FirstOrDefaultAsync(f => f.TenantId == auth.TenantId && f.Id == floorId, ct);

        if (floor is null)
            return FacilityOperationResult<FloorResponse>.NotFound("Floor was not found.");

        if (!await HasSiteAccessAsync(auth.Context, floor.SiteId, ct))
            return FacilityOperationResult<FloorResponse>.Forbidden("You do not have site access for this floor.", "SITE_ACCESS_DENIED");

        return FacilityOperationResult<FloorResponse>.Ok(MapFloor(floor));
    }

    public async Task<FacilityOperationResult<FloorResponse>> CreateFloorAsync(CreateFloorRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var auth = await AuthorizeAsync<FloorResponse>(PermissionCatalog.Tenant.FacilitiesManage, ct);
        if (!auth.Allowed) return auth.Error!;

        return await ExecuteMutationAsync(auth.TenantId, async () =>
        {
            var building = await _dbContext.Buildings.AsNoTracking()
                .FirstOrDefaultAsync(b => b.TenantId == auth.TenantId && b.Id == request.BuildingId, ct);
            if (building is null) return FacilityOperationResult<FloorResponse>.NotFound("Parent building was not found.");
            if (!await HasSiteAccessAsync(auth.Context, building.SiteId, ct))
                return FacilityOperationResult<FloorResponse>.Forbidden("You do not have site access for this building.", "SITE_ACCESS_DENIED");
            if (building.Status != FacilityLifecycleStatus.Active)
                return FacilityOperationResult<FloorResponse>.Conflict("Cannot create a floor under an archived building.", "PARENT_ARCHIVED");

            var now = _timeProvider.GetUtcNow().UtcDateTime;
            Floor floor;
            try
            {
                floor = Floor.Create(building, request.FloorNumber, request.Code, request.Name, request.Description, now);
            }
            catch (Exception ex) when (ex is ArgumentException or ArgumentOutOfRangeException)
            {
                return FacilityOperationResult<FloorResponse>.BadRequest(ex.Message);
            }

            var dup = await _dbContext.Floors.AsNoTracking().AnyAsync(
                f => f.TenantId == auth.TenantId && f.BuildingId == building.Id &&
                     (f.Code == floor.Code || f.FloorNumber == floor.FloorNumber),
                ct);
            if (dup)
                return FacilityOperationResult<FloorResponse>.Conflict("Floor code or floor number already exists in this building.", "DUPLICATE_FLOOR");

            _dbContext.Floors.Add(floor);
            _dbContext.TenantAuditEvents.Add(TenantAuditEvent.Create(
                auth.TenantId, auth.ActorUserId, "FloorCreated", "None", FacilityLifecycleStatus.Active.ToString(),
                $"Created floor {floor.Id} ({floor.Code}, #{floor.FloorNumber}) in building {building.Id} v{floor.Version}", now));

            await _dbContext.SaveChangesAsync(ct);
            return FacilityOperationResult<FloorResponse>.Created(MapFloor(floor));
        }, ct);
    }

    public async Task<FacilityOperationResult<FloorResponse>> UpdateFloorAsync(Guid floorId, UpdateFloorRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var auth = await AuthorizeAsync<FloorResponse>(PermissionCatalog.Tenant.FacilitiesManage, ct);
        if (!auth.Allowed) return auth.Error!;

        return await ExecuteMutationAsync(auth.TenantId, async () =>
        {
            var floor = await _dbContext.Floors.FirstOrDefaultAsync(f => f.TenantId == auth.TenantId && f.Id == floorId, ct);
            if (floor is null) return FacilityOperationResult<FloorResponse>.NotFound("Floor was not found.");
            if (!await HasSiteAccessAsync(auth.Context, floor.SiteId, ct))
                return FacilityOperationResult<FloorResponse>.Forbidden("You do not have site access for this floor.", "SITE_ACCESS_DENIED");
            if (floor.Version != request.ExpectedVersion)
                return FacilityOperationResult<FloorResponse>.Conflict("Floor was modified concurrently.", "CONCURRENCY_CONFLICT");

            if (floor.FloorNumber != request.FloorNumber)
            {
                var dupNum = await _dbContext.Floors.AsNoTracking().AnyAsync(
                    f => f.TenantId == auth.TenantId && f.BuildingId == floor.BuildingId &&
                         f.Id != floor.Id && f.FloorNumber == request.FloorNumber,
                    ct);
                if (dupNum)
                    return FacilityOperationResult<FloorResponse>.Conflict($"Floor number {request.FloorNumber} already exists in this building.", "DUPLICATE_FLOOR_NUMBER");
            }

            var now = _timeProvider.GetUtcNow().UtcDateTime;
            bool changed;
            try
            {
                changed = floor.UpdateMetadata(request.FloorNumber, request.Name, request.Description, now);
            }
            catch (Exception ex) when (ex is ArgumentException or ArgumentOutOfRangeException or InvalidOperationException)
            {
                return ex is InvalidOperationException
                    ? FacilityOperationResult<FloorResponse>.Conflict(ex.Message, "INVALID_LIFECYCLE_STATE")
                    : FacilityOperationResult<FloorResponse>.BadRequest(ex.Message);
            }

            if (!changed) return FacilityOperationResult<FloorResponse>.Ok(MapFloor(floor));

            _dbContext.TenantAuditEvents.Add(TenantAuditEvent.Create(
                auth.TenantId, auth.ActorUserId, "FloorUpdated", floor.Status.ToString(), floor.Status.ToString(),
                $"Updated floor {floor.Id} ({floor.Code}) v{floor.Version}", now));

            await _dbContext.SaveChangesAsync(ct);
            return FacilityOperationResult<FloorResponse>.Ok(MapFloor(floor));
        }, ct);
    }

    public async Task<FacilityOperationResult<FloorResponse>> ArchiveFloorAsync(Guid floorId, long expectedVersion, CancellationToken ct = default)
    {
        var auth = await AuthorizeAsync<FloorResponse>(PermissionCatalog.Tenant.FacilitiesManage, ct);
        if (!auth.Allowed) return auth.Error!;

        return await ExecuteMutationAsync(auth.TenantId, async () =>
        {
            var floor = await _dbContext.Floors.FirstOrDefaultAsync(f => f.TenantId == auth.TenantId && f.Id == floorId, ct);
            if (floor is null) return FacilityOperationResult<FloorResponse>.NotFound("Floor was not found.");
            if (!await HasSiteAccessAsync(auth.Context, floor.SiteId, ct))
                return FacilityOperationResult<FloorResponse>.Forbidden("You do not have site access for this floor.", "SITE_ACCESS_DENIED");
            if (floor.Version != expectedVersion)
                return FacilityOperationResult<FloorResponse>.Conflict("Floor was modified concurrently.", "CONCURRENCY_CONFLICT");

            var hasActiveUnits = await _dbContext.FacilityUnits.AsNoTracking()
                .AnyAsync(u => u.TenantId == auth.TenantId && u.FloorId == floorId && u.Status == FacilityLifecycleStatus.Active, ct);
            if (hasActiveUnits)
                return FacilityOperationResult<FloorResponse>.Conflict("Cannot archive a floor that still has active units.", "ACTIVE_CHILDREN_EXIST");

            var hasActiveAssets = await _dbContext.Assets.AsNoTracking()
                .AnyAsync(a => a.TenantId == auth.TenantId && a.FloorId == floorId && a.Status != AssetStatus.Archived, ct);
            if (hasActiveAssets)
                return FacilityOperationResult<FloorResponse>.Conflict("Cannot archive a floor that still has non-archived assets.", "ACTIVE_ASSETS_EXIST");

            var hasActiveWorkOrders = await _dbContext.WorkOrders.AsNoTracking()
                .AnyAsync(w => w.TenantId == auth.TenantId && w.FloorId == floorId && w.Status != WorkOrderStatus.Closed && w.Status != WorkOrderStatus.Cancelled, ct);
            if (hasActiveWorkOrders)
                return FacilityOperationResult<FloorResponse>.Conflict("Cannot archive a floor that still has active work orders.", "ACTIVE_WORK_ORDERS_EXIST");

            var now = _timeProvider.GetUtcNow().UtcDateTime;
            if (!floor.Archive(now)) return FacilityOperationResult<FloorResponse>.Ok(MapFloor(floor));

            _dbContext.TenantAuditEvents.Add(TenantAuditEvent.Create(
                auth.TenantId, auth.ActorUserId, "FloorArchived", FacilityLifecycleStatus.Active.ToString(), FacilityLifecycleStatus.Archived.ToString(),
                $"Archived floor {floor.Id} ({floor.Code}) v{floor.Version}", now));

            await _dbContext.SaveChangesAsync(ct);
            return FacilityOperationResult<FloorResponse>.Ok(MapFloor(floor));
        }, ct);
    }

    public async Task<FacilityOperationResult<FloorResponse>> RestoreFloorAsync(Guid floorId, long expectedVersion, CancellationToken ct = default)
    {
        var auth = await AuthorizeAsync<FloorResponse>(PermissionCatalog.Tenant.FacilitiesManage, ct);
        if (!auth.Allowed) return auth.Error!;

        return await ExecuteMutationAsync(auth.TenantId, async () =>
        {
            var floor = await _dbContext.Floors.FirstOrDefaultAsync(f => f.TenantId == auth.TenantId && f.Id == floorId, ct);
            if (floor is null) return FacilityOperationResult<FloorResponse>.NotFound("Floor was not found.");
            if (!await HasSiteAccessAsync(auth.Context, floor.SiteId, ct))
                return FacilityOperationResult<FloorResponse>.Forbidden("You do not have site access for this floor.", "SITE_ACCESS_DENIED");
            if (floor.Version != expectedVersion)
                return FacilityOperationResult<FloorResponse>.Conflict("Floor was modified concurrently.", "CONCURRENCY_CONFLICT");

            var building = await _dbContext.Buildings.AsNoTracking()
                .FirstOrDefaultAsync(b => b.TenantId == auth.TenantId && b.Id == floor.BuildingId, ct);
            if (building is null || building.Status != FacilityLifecycleStatus.Active)
                return FacilityOperationResult<FloorResponse>.Conflict("Cannot restore floor while parent building is archived.", "PARENT_ARCHIVED");

            var now = _timeProvider.GetUtcNow().UtcDateTime;
            if (!floor.Restore(building, now)) return FacilityOperationResult<FloorResponse>.Ok(MapFloor(floor));

            _dbContext.TenantAuditEvents.Add(TenantAuditEvent.Create(
                auth.TenantId, auth.ActorUserId, "FloorRestored", FacilityLifecycleStatus.Archived.ToString(), FacilityLifecycleStatus.Active.ToString(),
                $"Restored floor {floor.Id} ({floor.Code}) v{floor.Version}", now));

            await _dbContext.SaveChangesAsync(ct);
            return FacilityOperationResult<FloorResponse>.Ok(MapFloor(floor));
        }, ct);
    }

    // =========================================================================
    // UNITS
    // =========================================================================

    public async Task<FacilityOperationResult<PagedResult<FacilityUnitResponse>>> ListUnitsAsync(FacilityQueryParameters query, CancellationToken ct = default)
    {
        var auth = await AuthorizeAsync<PagedResult<FacilityUnitResponse>>(PermissionCatalog.Tenant.FacilitiesRead, ct);
        if (!auth.Allowed) return auth.Error!;

        var (page, pageSize) = NormalizePaging(query);
        var authorizedSites = await GetAuthorizedSiteIdsAsync(auth.Context, ct);
        if (authorizedSites is not null && authorizedSites.Count == 0)
        {
            return FacilityOperationResult<PagedResult<FacilityUnitResponse>>.Ok(
                new PagedResult<FacilityUnitResponse>(Array.Empty<FacilityUnitResponse>(), page, pageSize, 0));
        }

        var q = _dbContext.FacilityUnits.AsNoTracking().Where(u => u.TenantId == auth.TenantId);
        if (authorizedSites is not null) q = q.Where(u => authorizedSites.Contains(u.SiteId));
        if (query.ParentId.HasValue) q = q.Where(u => u.FloorId == query.ParentId.Value);
        if (query.Status.HasValue) q = q.Where(u => u.Status == query.Status.Value);
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var term = query.Search.Trim().ToLowerInvariant();
            q = q.Where(u => u.Name.ToLower().Contains(term) || u.Code.ToLower().Contains(term));
        }

        q = query.SortDescending ? q.OrderByDescending(u => u.Code).ThenBy(u => u.Id) : q.OrderBy(u => u.Code).ThenBy(u => u.Id);
        var total = await q.CountAsync(ct);
        var items = await q.Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct);
        return FacilityOperationResult<PagedResult<FacilityUnitResponse>>.Ok(
            new PagedResult<FacilityUnitResponse>(items.Select(MapUnit).ToList(), page, pageSize, total));
    }

    public async Task<FacilityOperationResult<FacilityUnitResponse>> GetUnitAsync(Guid unitId, CancellationToken ct = default)
    {
        var auth = await AuthorizeAsync<FacilityUnitResponse>(PermissionCatalog.Tenant.FacilitiesRead, ct);
        if (!auth.Allowed) return auth.Error!;

        var unit = await _dbContext.FacilityUnits.AsNoTracking()
            .FirstOrDefaultAsync(u => u.TenantId == auth.TenantId && u.Id == unitId, ct);

        if (unit is null)
            return FacilityOperationResult<FacilityUnitResponse>.NotFound("Unit was not found.");

        if (!await HasSiteAccessAsync(auth.Context, unit.SiteId, ct))
            return FacilityOperationResult<FacilityUnitResponse>.Forbidden("You do not have site access for this unit.", "SITE_ACCESS_DENIED");

        return FacilityOperationResult<FacilityUnitResponse>.Ok(MapUnit(unit));
    }

    public async Task<FacilityOperationResult<FacilityUnitResponse>> CreateUnitAsync(CreateFacilityUnitRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var auth = await AuthorizeAsync<FacilityUnitResponse>(PermissionCatalog.Tenant.FacilitiesManage, ct);
        if (!auth.Allowed) return auth.Error!;

        return await ExecuteMutationAsync(auth.TenantId, async () =>
        {
            var floor = await _dbContext.Floors.AsNoTracking()
                .FirstOrDefaultAsync(f => f.TenantId == auth.TenantId && f.Id == request.FloorId, ct);
            if (floor is null) return FacilityOperationResult<FacilityUnitResponse>.NotFound("Parent floor was not found.");
            if (!await HasSiteAccessAsync(auth.Context, floor.SiteId, ct))
                return FacilityOperationResult<FacilityUnitResponse>.Forbidden("You do not have site access for this floor.", "SITE_ACCESS_DENIED");
            if (floor.Status != FacilityLifecycleStatus.Active)
                return FacilityOperationResult<FacilityUnitResponse>.Conflict("Cannot create a unit under an archived floor.", "PARENT_ARCHIVED");

            var now = _timeProvider.GetUtcNow().UtcDateTime;
            FacilityUnit unit;
            try
            {
                unit = FacilityUnit.Create(floor, request.Code, request.Name, request.UnitType, request.Description, now);
            }
            catch (ArgumentException ex)
            {
                return FacilityOperationResult<FacilityUnitResponse>.BadRequest(ex.Message);
            }

            var dup = await _dbContext.FacilityUnits.AsNoTracking()
                .AnyAsync(u => u.TenantId == auth.TenantId && u.FloorId == floor.Id && u.Code == unit.Code, ct);
            if (dup)
                return FacilityOperationResult<FacilityUnitResponse>.Conflict($"Unit code '{unit.Code}' already exists on this floor.", "DUPLICATE_CODE");

            _dbContext.FacilityUnits.Add(unit);
            _dbContext.TenantAuditEvents.Add(TenantAuditEvent.Create(
                auth.TenantId, auth.ActorUserId, "FacilityUnitCreated", "None", FacilityLifecycleStatus.Active.ToString(),
                $"Created unit {unit.Id} ({unit.Code}) on floor {floor.Id} v{unit.Version}", now));

            await _dbContext.SaveChangesAsync(ct);
            return FacilityOperationResult<FacilityUnitResponse>.Created(MapUnit(unit));
        }, ct);
    }

    public async Task<FacilityOperationResult<FacilityUnitResponse>> UpdateUnitAsync(Guid unitId, UpdateFacilityUnitRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var auth = await AuthorizeAsync<FacilityUnitResponse>(PermissionCatalog.Tenant.FacilitiesManage, ct);
        if (!auth.Allowed) return auth.Error!;

        return await ExecuteMutationAsync(auth.TenantId, async () =>
        {
            var unit = await _dbContext.FacilityUnits.FirstOrDefaultAsync(u => u.TenantId == auth.TenantId && u.Id == unitId, ct);
            if (unit is null) return FacilityOperationResult<FacilityUnitResponse>.NotFound("Unit was not found.");
            if (!await HasSiteAccessAsync(auth.Context, unit.SiteId, ct))
                return FacilityOperationResult<FacilityUnitResponse>.Forbidden("You do not have site access for this unit.", "SITE_ACCESS_DENIED");
            if (unit.Version != request.ExpectedVersion)
                return FacilityOperationResult<FacilityUnitResponse>.Conflict("Unit was modified concurrently.", "CONCURRENCY_CONFLICT");

            var now = _timeProvider.GetUtcNow().UtcDateTime;
            bool changed;
            try
            {
                changed = unit.UpdateMetadata(request.Name, request.UnitType, request.Description, now);
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
            {
                return ex is InvalidOperationException
                    ? FacilityOperationResult<FacilityUnitResponse>.Conflict(ex.Message, "INVALID_LIFECYCLE_STATE")
                    : FacilityOperationResult<FacilityUnitResponse>.BadRequest(ex.Message);
            }

            if (!changed) return FacilityOperationResult<FacilityUnitResponse>.Ok(MapUnit(unit));

            _dbContext.TenantAuditEvents.Add(TenantAuditEvent.Create(
                auth.TenantId, auth.ActorUserId, "FacilityUnitUpdated", unit.Status.ToString(), unit.Status.ToString(),
                $"Updated unit {unit.Id} ({unit.Code}) v{unit.Version}", now));

            await _dbContext.SaveChangesAsync(ct);
            return FacilityOperationResult<FacilityUnitResponse>.Ok(MapUnit(unit));
        }, ct);
    }

    public async Task<FacilityOperationResult<FacilityUnitResponse>> ArchiveUnitAsync(Guid unitId, long expectedVersion, CancellationToken ct = default)
    {
        var auth = await AuthorizeAsync<FacilityUnitResponse>(PermissionCatalog.Tenant.FacilitiesManage, ct);
        if (!auth.Allowed) return auth.Error!;

        return await ExecuteMutationAsync(auth.TenantId, async () =>
        {
            var unit = await _dbContext.FacilityUnits.FirstOrDefaultAsync(u => u.TenantId == auth.TenantId && u.Id == unitId, ct);
            if (unit is null) return FacilityOperationResult<FacilityUnitResponse>.NotFound("Unit was not found.");
            if (!await HasSiteAccessAsync(auth.Context, unit.SiteId, ct))
                return FacilityOperationResult<FacilityUnitResponse>.Forbidden("You do not have site access for this unit.", "SITE_ACCESS_DENIED");
            if (unit.Version != expectedVersion)
                return FacilityOperationResult<FacilityUnitResponse>.Conflict("Unit was modified concurrently.", "CONCURRENCY_CONFLICT");

            var hasActiveAssets = await _dbContext.Assets.AsNoTracking()
                .AnyAsync(a => a.TenantId == auth.TenantId && a.FacilityUnitId == unitId && a.Status != AssetStatus.Archived, ct);
            if (hasActiveAssets)
                return FacilityOperationResult<FacilityUnitResponse>.Conflict("Cannot archive a unit that still has non-archived assets.", "ACTIVE_ASSETS_EXIST");

            var hasActiveWorkOrders = await _dbContext.WorkOrders.AsNoTracking()
                .AnyAsync(w => w.TenantId == auth.TenantId && w.FacilityUnitId == unitId && w.Status != WorkOrderStatus.Closed && w.Status != WorkOrderStatus.Cancelled, ct);
            if (hasActiveWorkOrders)
                return FacilityOperationResult<FacilityUnitResponse>.Conflict("Cannot archive a unit that still has active work orders.", "ACTIVE_WORK_ORDERS_EXIST");

            var now = _timeProvider.GetUtcNow().UtcDateTime;
            if (!unit.Archive(now)) return FacilityOperationResult<FacilityUnitResponse>.Ok(MapUnit(unit));

            _dbContext.TenantAuditEvents.Add(TenantAuditEvent.Create(
                auth.TenantId, auth.ActorUserId, "FacilityUnitArchived", FacilityLifecycleStatus.Active.ToString(), FacilityLifecycleStatus.Archived.ToString(),
                $"Archived unit {unit.Id} ({unit.Code}) v{unit.Version}", now));

            await _dbContext.SaveChangesAsync(ct);
            return FacilityOperationResult<FacilityUnitResponse>.Ok(MapUnit(unit));
        }, ct);
    }

    public async Task<FacilityOperationResult<FacilityUnitResponse>> RestoreUnitAsync(Guid unitId, long expectedVersion, CancellationToken ct = default)
    {
        var auth = await AuthorizeAsync<FacilityUnitResponse>(PermissionCatalog.Tenant.FacilitiesManage, ct);
        if (!auth.Allowed) return auth.Error!;

        return await ExecuteMutationAsync(auth.TenantId, async () =>
        {
            var unit = await _dbContext.FacilityUnits.FirstOrDefaultAsync(u => u.TenantId == auth.TenantId && u.Id == unitId, ct);
            if (unit is null) return FacilityOperationResult<FacilityUnitResponse>.NotFound("Unit was not found.");
            if (!await HasSiteAccessAsync(auth.Context, unit.SiteId, ct))
                return FacilityOperationResult<FacilityUnitResponse>.Forbidden("You do not have site access for this unit.", "SITE_ACCESS_DENIED");
            if (unit.Version != expectedVersion)
                return FacilityOperationResult<FacilityUnitResponse>.Conflict("Unit was modified concurrently.", "CONCURRENCY_CONFLICT");

            var hasActiveAssets = await _dbContext.Assets.AsNoTracking()
                .AnyAsync(a => a.TenantId == auth.TenantId && a.FacilityUnitId == unitId && a.Status != AssetStatus.Archived, ct);
            if (hasActiveAssets)
                return FacilityOperationResult<FacilityUnitResponse>.Conflict("Cannot archive a unit that still has non-archived assets.", "ACTIVE_ASSETS_EXIST");

            var hasActiveWorkOrders = await _dbContext.WorkOrders.AsNoTracking()
                .AnyAsync(w => w.TenantId == auth.TenantId && w.FacilityUnitId == unitId && w.Status != WorkOrderStatus.Closed && w.Status != WorkOrderStatus.Cancelled, ct);
            if (hasActiveWorkOrders)
                return FacilityOperationResult<FacilityUnitResponse>.Conflict("Cannot archive a unit that still has active work orders.", "ACTIVE_WORK_ORDERS_EXIST");

            var floor = await _dbContext.Floors.AsNoTracking()
                .FirstOrDefaultAsync(f => f.TenantId == auth.TenantId && f.Id == unit.FloorId, ct);
            if (floor is null || floor.Status != FacilityLifecycleStatus.Active)
                return FacilityOperationResult<FacilityUnitResponse>.Conflict("Cannot restore unit while parent floor is archived.", "PARENT_ARCHIVED");

            var now = _timeProvider.GetUtcNow().UtcDateTime;
            if (!unit.Restore(floor, now)) return FacilityOperationResult<FacilityUnitResponse>.Ok(MapUnit(unit));

            _dbContext.TenantAuditEvents.Add(TenantAuditEvent.Create(
                auth.TenantId, auth.ActorUserId, "FacilityUnitRestored", FacilityLifecycleStatus.Archived.ToString(), FacilityLifecycleStatus.Active.ToString(),
                $"Restored unit {unit.Id} ({unit.Code}) v{unit.Version}", now));

            await _dbContext.SaveChangesAsync(ct);
            return FacilityOperationResult<FacilityUnitResponse>.Ok(MapUnit(unit));
        }, ct);
    }

    // =========================================================================
    // TRANSACTION & MAPPING HELPERS
    // =========================================================================

    private async Task<FacilityOperationResult<T>> ExecuteMutationAsync<T>(
        Guid tenantId,
        Func<Task<FacilityOperationResult<T>>> action,
        CancellationToken ct)
    {
        try
        {
            var strategy = _dbContext.Database.CreateExecutionStrategy();
            return await strategy.ExecuteAsync(async () =>
            {
                await using var tx = await _dbContext.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
                await AcquireTenantFacilityLockAsync(tenantId, ct);

                var res = await action();
                if (!res.IsSuccess)
                {
                    await tx.RollbackAsync(ct);
                    return res;
                }

                await tx.CommitAsync(ct);
                return res;
            });
        }
        catch (DbUpdateConcurrencyException)
        {
            _dbContext.ChangeTracker.Clear();
            return FacilityOperationResult<T>.Conflict("Concurrent modification detected.", "CONCURRENCY_CONFLICT");
        }
        catch (DbUpdateException ex)
        {
            _dbContext.ChangeTracker.Clear();
            _logger.LogWarning(ex, "Database constraint violation during facility mutation for Tenant {TenantId}.", tenantId);
            return FacilityOperationResult<T>.Conflict("Facility constraint conflict.", "CONSTRAINT_CONFLICT");
        }
    }

    private static SiteResponse MapSite(Site s) => new(
        s.Id, s.TenantId, s.Code, s.Name, s.Description, s.AddressLine1, s.City, s.StateProvince,
        s.PostalCode, s.Country, s.TimeZoneId, s.ContactName, s.ContactEmail, s.ContactPhone,
        s.Status.ToString(), s.ArchivedAtUtc, s.CreatedAtUtc, s.UpdatedAtUtc, s.Version);

    private static BuildingResponse MapBuilding(Building b) => new(
        b.Id, b.TenantId, b.SiteId, b.Code, b.Name, b.Description,
        b.Status.ToString(), b.ArchivedAtUtc, b.CreatedAtUtc, b.UpdatedAtUtc, b.Version);

    private static FloorResponse MapFloor(Floor f) => new(
        f.Id, f.TenantId, f.SiteId, f.BuildingId, f.FloorNumber, f.Code, f.Name, f.Description,
        f.Status.ToString(), f.ArchivedAtUtc, f.CreatedAtUtc, f.UpdatedAtUtc, f.Version);

    private static FacilityUnitResponse MapUnit(FacilityUnit u) => new(
        u.Id, u.TenantId, u.SiteId, u.BuildingId, u.FloorId, u.Code, u.Name, u.UnitType, u.Description,
        u.Status.ToString(), u.ArchivedAtUtc, u.CreatedAtUtc, u.UpdatedAtUtc, u.Version);
}

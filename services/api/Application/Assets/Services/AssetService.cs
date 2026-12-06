namespace MaintenX.Api.Application.Assets.Services;

using System.Data;
using MaintenX.Api.Application.Assets.Contracts;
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

public sealed class AssetService : IAssetService
{
    private readonly MaintenXDbContext _dbContext;
    private readonly ITenantPermissionEvaluator _permissionEvaluator;
    private readonly ISiteAccessEvaluator _siteAccessEvaluator;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<AssetService> _logger;

    public AssetService(
        MaintenXDbContext dbContext,
        ITenantPermissionEvaluator permissionEvaluator,
        ISiteAccessEvaluator siteAccessEvaluator,
        TimeProvider timeProvider,
        ILogger<AssetService> logger)
    {
        _dbContext = dbContext ?? throw new ArgumentNullException(nameof(dbContext));
        _permissionEvaluator = permissionEvaluator ?? throw new ArgumentNullException(nameof(permissionEvaluator));
        _siteAccessEvaluator = siteAccessEvaluator ?? throw new ArgumentNullException(nameof(siteAccessEvaluator));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    private sealed record AssetAuthContext(
        Guid TenantId,
        Guid ActorUserId,
        Guid MembershipId,
        TenantMembershipRole TenantRole);

    private async Task<(bool Allowed, Guid TenantId, Guid ActorUserId, AssetAuthContext Context, AssetOperationResult<T>? Error)> AuthorizeAsync<T>(
        PermissionKey requiredPermission,
        CancellationToken ct)
    {
        var eval = await _permissionEvaluator.EvaluateAsync(requiredPermission, cancellationToken: ct);
        if (!eval.IsAllowed || !eval.TenantId.HasValue || !eval.UserId.HasValue || !eval.MembershipId.HasValue || !eval.TenantRole.HasValue)
        {
            return (false, Guid.Empty, Guid.Empty, default!, AssetOperationResult<T>.Forbidden(
                eval.DenialReason ?? "You do not have permission to perform this asset operation."));
        }

        var ctx = new AssetAuthContext(eval.TenantId.Value, eval.UserId.Value, eval.MembershipId.Value, eval.TenantRole.Value);
        return (true, eval.TenantId.Value, eval.UserId.Value, ctx, null);
    }

    private Task<bool> HasSiteAccessAsync(AssetAuthContext ctx, Guid siteId, CancellationToken ct) =>
        _siteAccessEvaluator.HasSiteAccessAsync(ctx.TenantId, ctx.MembershipId, ctx.TenantRole, siteId, ct);

    private Task<IReadOnlySet<Guid>?> GetAuthorizedSiteIdsAsync(AssetAuthContext ctx, CancellationToken ct) =>
        _siteAccessEvaluator.GetAuthorizedSiteIdsAsync(ctx.TenantId, ctx.MembershipId, ctx.TenantRole, ct);

    /// <summary>
    /// Shares the same per-tenant advisory lock key as FacilityService so facility archive
    /// and asset creation/move/restore are strictly serialized within a tenant.
    /// </summary>
    private async Task AcquireTenantAssetFacilityLockAsync(Guid tenantId, CancellationToken ct)
    {
        var lockKey = BitConverter.ToInt64(tenantId.ToByteArray(), 0) ^ 0x5A4B3C2D1E0FL;
        await _dbContext.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock({lockKey});", ct);
    }

    private async Task<AssetOperationResult<T>> ExecuteMutationAsync<T>(
        Guid tenantId,
        Func<Task<AssetOperationResult<T>>> action,
        CancellationToken ct)
    {
        var strategy = _dbContext.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(async () =>
        {
            await using var tx = await _dbContext.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
            try
            {
                await AcquireTenantAssetFacilityLockAsync(tenantId, ct);
                var result = await action();
                if (!result.IsSuccess)
                {
                    await tx.RollbackAsync(ct);
                    return result;
                }

                await tx.CommitAsync(ct);
                return result;
            }
            catch (DbUpdateConcurrencyException)
            {
                await tx.RollbackAsync(ct);
                return AssetOperationResult<T>.Conflict("The resource was modified concurrently.", "CONCURRENCY_CONFLICT");
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
            {
                await tx.RollbackAsync(ct);
                return AssetOperationResult<T>.Validation(ex.Message);
            }
            catch (DbUpdateException ex)
            {
                await tx.RollbackAsync(ct);
                _logger.LogWarning(ex, "Database constraint violation during asset mutation for tenant {TenantId}", tenantId);
                return AssetOperationResult<T>.Conflict("Operation violated a database uniqueness or referential constraint.", "CONSTRAINT_CONFLICT");
            }
        });
    }

    private static (int Page, int PageSize) NormalizePaging(int page, int pageSize) =>
        (page < 1 ? 1 : page, pageSize < 1 ? 25 : Math.Min(pageSize, 100));

    private DateOnly TodayUtc() => DateOnly.FromDateTime(_timeProvider.GetUtcNow().UtcDateTime);

    // =========================================================================
    // ASSET CATEGORIES
    // =========================================================================

    public async Task<AssetOperationResult<PagedResult<AssetCategoryResponse>>> ListCategoriesAsync(
        AssetCategoryQueryParameters query,
        CancellationToken ct = default)
    {
        var auth = await AuthorizeAsync<PagedResult<AssetCategoryResponse>>(PermissionCatalog.Tenant.AssetsRead, ct);
        if (!auth.Allowed) return auth.Error!;

        var (page, pageSize) = NormalizePaging(query.Page, query.PageSize);
        var q = _dbContext.AssetCategories.AsNoTracking().Where(c => c.TenantId == auth.TenantId);

        if (query.Status.HasValue)
            q = q.Where(c => c.Status == query.Status.Value);

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var term = query.Search.Trim().ToLowerInvariant();
            q = q.Where(c => c.Name.ToLower().Contains(term) || c.Code.ToLower().Contains(term));
        }

        q = (query.SortBy?.ToLowerInvariant(), query.SortDescending) switch
        {
            ("code", true) => q.OrderByDescending(c => c.Code).ThenBy(c => c.Id),
            ("code", false) => q.OrderBy(c => c.Code).ThenBy(c => c.Id),
            ("created", true) => q.OrderByDescending(c => c.CreatedAtUtc).ThenBy(c => c.Id),
            ("created", false) => q.OrderBy(c => c.CreatedAtUtc).ThenBy(c => c.Id),
            (_, true) => q.OrderByDescending(c => c.Name).ThenBy(c => c.Id),
            _ => q.OrderBy(c => c.Name).ThenBy(c => c.Id)
        };

        var total = await q.CountAsync(ct);
        var items = await q.Skip((page - 1) * pageSize).Take(pageSize)
            .Select(c => MapCategory(c))
            .ToListAsync(ct);

        return AssetOperationResult<PagedResult<AssetCategoryResponse>>.Ok(new PagedResult<AssetCategoryResponse>(items, page, pageSize, total));
    }

    public async Task<AssetOperationResult<AssetCategoryResponse>> GetCategoryAsync(Guid categoryId, CancellationToken ct = default)
    {
        var auth = await AuthorizeAsync<AssetCategoryResponse>(PermissionCatalog.Tenant.AssetsRead, ct);
        if (!auth.Allowed) return auth.Error!;

        var category = await _dbContext.AssetCategories.AsNoTracking()
            .FirstOrDefaultAsync(c => c.TenantId == auth.TenantId && c.Id == categoryId, ct);

        return category is null
            ? AssetOperationResult<AssetCategoryResponse>.NotFound("Asset category was not found.")
            : AssetOperationResult<AssetCategoryResponse>.Ok(MapCategory(category));
    }

    public async Task<AssetOperationResult<AssetCategoryResponse>> CreateCategoryAsync(CreateAssetCategoryRequest request, CancellationToken ct = default)
    {
        var auth = await AuthorizeAsync<AssetCategoryResponse>(PermissionCatalog.Tenant.AssetsManage, ct);
        if (!auth.Allowed) return auth.Error!;

        return await ExecuteMutationAsync(auth.TenantId, async () =>
        {
            var normalizedCode = Site.NormalizeAndValidateCode(request.Code);
            var exists = await _dbContext.AssetCategories.AsNoTracking()
                .AnyAsync(c => c.TenantId == auth.TenantId && c.Code == normalizedCode, ct);
            if (exists)
                return AssetOperationResult<AssetCategoryResponse>.Conflict($"Asset category code '{normalizedCode}' already exists.", "CATEGORY_CODE_EXISTS");

            var now = _timeProvider.GetUtcNow().UtcDateTime;
            var category = AssetCategory.Create(auth.TenantId, normalizedCode, request.Name, request.Description, now);
            _dbContext.AssetCategories.Add(category);
            _dbContext.TenantAuditEvents.Add(TenantAuditEvent.Create(
                auth.TenantId, auth.ActorUserId, "AssetCategoryCreated", "None", AssetCategoryStatus.Active.ToString(),
                $"Created asset category {category.Id} ({category.Code})", now));

            await _dbContext.SaveChangesAsync(ct);
            return AssetOperationResult<AssetCategoryResponse>.Ok(MapCategory(category));
        }, ct);
    }

    public async Task<AssetOperationResult<AssetCategoryResponse>> UpdateCategoryAsync(Guid categoryId, UpdateAssetCategoryRequest request, CancellationToken ct = default)
    {
        var auth = await AuthorizeAsync<AssetCategoryResponse>(PermissionCatalog.Tenant.AssetsManage, ct);
        if (!auth.Allowed) return auth.Error!;

        return await ExecuteMutationAsync(auth.TenantId, async () =>
        {
            var category = await _dbContext.AssetCategories.FirstOrDefaultAsync(c => c.TenantId == auth.TenantId && c.Id == categoryId, ct);
            if (category is null) return AssetOperationResult<AssetCategoryResponse>.NotFound("Asset category was not found.");
            if (category.Version != request.ExpectedVersion)
                return AssetOperationResult<AssetCategoryResponse>.Conflict("Asset category was modified concurrently.", "CONCURRENCY_CONFLICT");

            var now = _timeProvider.GetUtcNow().UtcDateTime;
            if (!category.UpdateMetadata(request.Name, request.Description, now))
                return AssetOperationResult<AssetCategoryResponse>.Ok(MapCategory(category));

            _dbContext.TenantAuditEvents.Add(TenantAuditEvent.Create(
                auth.TenantId, auth.ActorUserId, "AssetCategoryUpdated", category.Status.ToString(), category.Status.ToString(),
                $"Updated asset category {category.Id} ({category.Code}) v{category.Version}", now));

            await _dbContext.SaveChangesAsync(ct);
            return AssetOperationResult<AssetCategoryResponse>.Ok(MapCategory(category));
        }, ct);
    }

    public async Task<AssetOperationResult<AssetCategoryResponse>> ArchiveCategoryAsync(Guid categoryId, long expectedVersion, CancellationToken ct = default)
    {
        var auth = await AuthorizeAsync<AssetCategoryResponse>(PermissionCatalog.Tenant.AssetsManage, ct);
        if (!auth.Allowed) return auth.Error!;

        return await ExecuteMutationAsync(auth.TenantId, async () =>
        {
            var category = await _dbContext.AssetCategories.FirstOrDefaultAsync(c => c.TenantId == auth.TenantId && c.Id == categoryId, ct);
            if (category is null) return AssetOperationResult<AssetCategoryResponse>.NotFound("Asset category was not found.");
            if (category.Version != expectedVersion)
                return AssetOperationResult<AssetCategoryResponse>.Conflict("Asset category was modified concurrently.", "CONCURRENCY_CONFLICT");

            var hasActiveAssets = await _dbContext.Assets.AsNoTracking()
                .AnyAsync(a => a.TenantId == auth.TenantId && a.CategoryId == categoryId && a.Status != AssetStatus.Archived, ct);
            if (hasActiveAssets)
                return AssetOperationResult<AssetCategoryResponse>.Conflict("Cannot archive an asset category that still has non-archived assets.", "ACTIVE_ASSETS_EXIST");

            var now = _timeProvider.GetUtcNow().UtcDateTime;
            category.Archive(now);
            _dbContext.TenantAuditEvents.Add(TenantAuditEvent.Create(
                auth.TenantId, auth.ActorUserId, "AssetCategoryArchived", AssetCategoryStatus.Active.ToString(), AssetCategoryStatus.Archived.ToString(),
                $"Archived asset category {category.Id} ({category.Code}) v{category.Version}", now));

            await _dbContext.SaveChangesAsync(ct);
            return AssetOperationResult<AssetCategoryResponse>.Ok(MapCategory(category));
        }, ct);
    }

    public async Task<AssetOperationResult<AssetCategoryResponse>> RestoreCategoryAsync(Guid categoryId, long expectedVersion, CancellationToken ct = default)
    {
        var auth = await AuthorizeAsync<AssetCategoryResponse>(PermissionCatalog.Tenant.AssetsManage, ct);
        if (!auth.Allowed) return auth.Error!;

        return await ExecuteMutationAsync(auth.TenantId, async () =>
        {
            var category = await _dbContext.AssetCategories.FirstOrDefaultAsync(c => c.TenantId == auth.TenantId && c.Id == categoryId, ct);
            if (category is null) return AssetOperationResult<AssetCategoryResponse>.NotFound("Asset category was not found.");
            if (category.Version != expectedVersion)
                return AssetOperationResult<AssetCategoryResponse>.Conflict("Asset category was modified concurrently.", "CONCURRENCY_CONFLICT");

            var now = _timeProvider.GetUtcNow().UtcDateTime;
            category.Restore(now);
            _dbContext.TenantAuditEvents.Add(TenantAuditEvent.Create(
                auth.TenantId, auth.ActorUserId, "AssetCategoryRestored", AssetCategoryStatus.Archived.ToString(), AssetCategoryStatus.Active.ToString(),
                $"Restored asset category {category.Id} ({category.Code}) v{category.Version}", now));

            await _dbContext.SaveChangesAsync(ct);
            return AssetOperationResult<AssetCategoryResponse>.Ok(MapCategory(category));
        }, ct);
    }

    // =========================================================================
    // ASSETS
    // =========================================================================

    public async Task<AssetOperationResult<PagedResult<AssetResponse>>> ListAssetsAsync(
        AssetQueryParameters query,
        CancellationToken ct = default)
    {
        var auth = await AuthorizeAsync<PagedResult<AssetResponse>>(PermissionCatalog.Tenant.AssetsRead, ct);
        if (!auth.Allowed) return auth.Error!;

        var (page, pageSize) = NormalizePaging(query.Page, query.PageSize);
        var authorizedSites = await GetAuthorizedSiteIdsAsync(auth.Context, ct);
        if (authorizedSites is not null && authorizedSites.Count == 0)
        {
            return AssetOperationResult<PagedResult<AssetResponse>>.Ok(
                new PagedResult<AssetResponse>(Array.Empty<AssetResponse>(), page, pageSize, 0));
        }

        var q = _dbContext.Assets.AsNoTracking().Where(a => a.TenantId == auth.TenantId);
        if (authorizedSites is not null)
        {
            q = q.Where(a => authorizedSites.Contains(a.SiteId));
        }

        if (query.CategoryId.HasValue) q = q.Where(a => a.CategoryId == query.CategoryId.Value);
        if (query.SiteId.HasValue) q = q.Where(a => a.SiteId == query.SiteId.Value);
        if (query.BuildingId.HasValue) q = q.Where(a => a.BuildingId == query.BuildingId.Value);
        if (query.FloorId.HasValue) q = q.Where(a => a.FloorId == query.FloorId.Value);
        if (query.FacilityUnitId.HasValue) q = q.Where(a => a.FacilityUnitId == query.FacilityUnitId.Value);
        if (query.Status.HasValue) q = q.Where(a => a.Status == query.Status.Value);

        var today = TodayUtc();
        var soonCutoff = today.AddDays(30);
        if (query.WarrantyStatus.HasValue)
        {
            q = query.WarrantyStatus.Value switch
            {
                WarrantyStatus.Unknown => q.Where(a => a.WarrantyEndDate == null),
                WarrantyStatus.NotStarted => q.Where(a => a.WarrantyEndDate != null && a.WarrantyStartDate != null && a.WarrantyStartDate > today),
                WarrantyStatus.Expired => q.Where(a => a.WarrantyEndDate != null && a.WarrantyEndDate < today && (a.WarrantyStartDate == null || a.WarrantyStartDate <= today)),
                WarrantyStatus.ExpiringSoon => q.Where(a => a.WarrantyEndDate != null && a.WarrantyEndDate >= today && a.WarrantyEndDate <= soonCutoff && (a.WarrantyStartDate == null || a.WarrantyStartDate <= today)),
                WarrantyStatus.Active => q.Where(a => a.WarrantyEndDate != null && a.WarrantyEndDate > soonCutoff && (a.WarrantyStartDate == null || a.WarrantyStartDate <= today)),
                _ => q
            };
        }

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var term = query.Search.Trim().ToLowerInvariant();
            q = q.Where(a =>
                a.Name.ToLower().Contains(term) ||
                a.AssetTag.ToLower().Contains(term) ||
                (a.SerialNumber != null && a.SerialNumber.ToLower().Contains(term)) ||
                (a.Manufacturer != null && a.Manufacturer.ToLower().Contains(term)));
        }

        q = (query.SortBy?.ToLowerInvariant(), query.SortDescending) switch
        {
            ("tag", true) => q.OrderByDescending(a => a.AssetTag).ThenBy(a => a.Id),
            ("tag", false) => q.OrderBy(a => a.AssetTag).ThenBy(a => a.Id),
            ("created", true) => q.OrderByDescending(a => a.CreatedAtUtc).ThenBy(a => a.Id),
            ("created", false) => q.OrderBy(a => a.CreatedAtUtc).ThenBy(a => a.Id),
            (_, true) => q.OrderByDescending(a => a.Name).ThenBy(a => a.Id),
            _ => q.OrderBy(a => a.Name).ThenBy(a => a.Id)
        };

        var total = await q.CountAsync(ct);
        var assets = await q.Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct);
        var mapped = await MapAssetsAsync(auth.TenantId, assets, today, ct);

        return AssetOperationResult<PagedResult<AssetResponse>>.Ok(new PagedResult<AssetResponse>(mapped, page, pageSize, total));
    }

    public async Task<AssetOperationResult<AssetResponse>> GetAssetAsync(Guid assetId, CancellationToken ct = default)
    {
        var auth = await AuthorizeAsync<AssetResponse>(PermissionCatalog.Tenant.AssetsRead, ct);
        if (!auth.Allowed) return auth.Error!;

        var asset = await _dbContext.Assets.AsNoTracking()
            .FirstOrDefaultAsync(a => a.TenantId == auth.TenantId && a.Id == assetId, ct);
        if (asset is null) return AssetOperationResult<AssetResponse>.NotFound("Asset was not found.");

        if (!await HasSiteAccessAsync(auth.Context, asset.SiteId, ct))
            return AssetOperationResult<AssetResponse>.Forbidden("You do not have site access for this asset.", "SITE_ACCESS_DENIED");

        var mapped = await MapAssetsAsync(auth.TenantId, new[] { asset }, TodayUtc(), ct);
        return AssetOperationResult<AssetResponse>.Ok(mapped[0]);
    }

    public async Task<AssetOperationResult<AssetResponse>> GetAssetByTagAsync(string assetTag, CancellationToken ct = default)
    {
        var auth = await AuthorizeAsync<AssetResponse>(PermissionCatalog.Tenant.AssetsRead, ct);
        if (!auth.Allowed) return auth.Error!;

        string normalizedTag;
        try
        {
            normalizedTag = Asset.NormalizeAndValidateAssetTag(assetTag);
        }
        catch (ArgumentException ex)
        {
            return AssetOperationResult<AssetResponse>.Validation(ex.Message);
        }

        var asset = await _dbContext.Assets.AsNoTracking()
            .FirstOrDefaultAsync(a => a.TenantId == auth.TenantId && a.AssetTag == normalizedTag, ct);
        if (asset is null) return AssetOperationResult<AssetResponse>.NotFound("Asset was not found.");

        if (!await HasSiteAccessAsync(auth.Context, asset.SiteId, ct))
            return AssetOperationResult<AssetResponse>.Forbidden("You do not have site access for this asset.", "SITE_ACCESS_DENIED");

        var mapped = await MapAssetsAsync(auth.TenantId, new[] { asset }, TodayUtc(), ct);
        return AssetOperationResult<AssetResponse>.Ok(mapped[0]);
    }

    public async Task<AssetOperationResult<AssetResponse>> CreateAssetAsync(
        CreateAssetRequest request,
        string? correlationId = null,
        CancellationToken ct = default)
    {
        var auth = await AuthorizeAsync<AssetResponse>(PermissionCatalog.Tenant.AssetsManage, ct);
        if (!auth.Allowed) return auth.Error!;

        return await ExecuteMutationAsync(auth.TenantId, async () =>
        {
            if (!await HasSiteAccessAsync(auth.Context, request.SiteId, ct))
                return AssetOperationResult<AssetResponse>.Forbidden("You do not have site access for this site.", "SITE_ACCESS_DENIED");

            var normalizedTag = Asset.NormalizeAndValidateAssetTag(request.AssetTag);
            var tagExists = await _dbContext.Assets.AsNoTracking()
                .AnyAsync(a => a.TenantId == auth.TenantId && a.AssetTag == normalizedTag, ct);
            if (tagExists)
                return AssetOperationResult<AssetResponse>.Conflict($"Asset tag '{normalizedTag}' already exists.", "ASSET_TAG_EXISTS");

            var catCheck = await ValidateActiveCategoryAsync<AssetResponse>(auth.TenantId, request.CategoryId, ct);
            if (catCheck is not null) return catCheck;

            var locCheck = await ValidateActiveLocationAsync<AssetResponse>(
                auth.TenantId, request.SiteId, request.BuildingId, request.FloorId, request.FacilityUnitId, ct);
            if (locCheck is not null) return locCheck;

            var now = _timeProvider.GetUtcNow().UtcDateTime;
            var asset = Asset.Create(
                auth.TenantId, request.CategoryId, normalizedTag, request.Name,
                request.Description, request.Manufacturer, request.ModelNumber, request.SerialNumber,
                request.SiteId, request.BuildingId, request.FloorId, request.FacilityUnitId,
                request.PurchaseDate, request.InstallationDate, request.WarrantyStartDate, request.WarrantyEndDate,
                request.WarrantyProvider, request.WarrantyNotes, request.InitialStatus, now);

            _dbContext.Assets.Add(asset);
            _dbContext.AssetLifecycleHistories.Add(AssetLifecycleHistory.Record(
                auth.TenantId, asset.Id, auth.ActorUserId, AssetLifecycleAction.Created,
                null, asset.Status, null, null, null, null,
                asset.SiteId, asset.BuildingId, asset.FloorId, asset.FacilityUnitId,
                "Asset created", now, asset.Version, correlationId));
            _dbContext.TenantAuditEvents.Add(TenantAuditEvent.Create(
                auth.TenantId, auth.ActorUserId, "AssetCreated", "None", asset.Status.ToString(),
                $"Created asset {asset.Id} ({asset.AssetTag})", now));

            await _dbContext.SaveChangesAsync(ct);
            var mapped = await MapAssetsAsync(auth.TenantId, new[] { asset }, TodayUtc(), ct);
            return AssetOperationResult<AssetResponse>.Ok(mapped[0]);
        }, ct);
    }

    public async Task<AssetOperationResult<AssetResponse>> UpdateAssetAsync(
        Guid assetId,
        UpdateAssetRequest request,
        string? correlationId = null,
        CancellationToken ct = default)
    {
        var auth = await AuthorizeAsync<AssetResponse>(PermissionCatalog.Tenant.AssetsManage, ct);
        if (!auth.Allowed) return auth.Error!;

        return await ExecuteMutationAsync(auth.TenantId, async () =>
        {
            var asset = await _dbContext.Assets.FirstOrDefaultAsync(a => a.TenantId == auth.TenantId && a.Id == assetId, ct);
            if (asset is null) return AssetOperationResult<AssetResponse>.NotFound("Asset was not found.");
            if (!await HasSiteAccessAsync(auth.Context, asset.SiteId, ct))
                return AssetOperationResult<AssetResponse>.Forbidden("You do not have site access for this asset.", "SITE_ACCESS_DENIED");
            if (asset.Version != request.ExpectedVersion)
                return AssetOperationResult<AssetResponse>.Conflict("Asset was modified concurrently.", "CONCURRENCY_CONFLICT");

            var hasActiveWorkOrders = await _dbContext.WorkOrders.AsNoTracking()
                .AnyAsync(w => w.TenantId == auth.TenantId && w.AssetId == assetId && w.Status != WorkOrderStatus.Closed && w.Status != WorkOrderStatus.Cancelled, ct);
            if (hasActiveWorkOrders)
                return AssetOperationResult<AssetResponse>.Conflict("Cannot archive an asset that still has active work orders.", "ACTIVE_WORK_ORDERS_EXIST");

            if (asset.CategoryId != request.CategoryId)
            {
                var catCheck = await ValidateActiveCategoryAsync<AssetResponse>(auth.TenantId, request.CategoryId, ct);
                if (catCheck is not null) return catCheck;
            }

            var now = _timeProvider.GetUtcNow().UtcDateTime;
            var changed = asset.UpdateMetadata(
                request.CategoryId, request.Name, request.Description, request.Manufacturer,
                request.ModelNumber, request.SerialNumber, request.PurchaseDate, request.InstallationDate,
                request.WarrantyStartDate, request.WarrantyEndDate, request.WarrantyProvider, request.WarrantyNotes, now);

            if (!changed)
            {
                var unchanged = await MapAssetsAsync(auth.TenantId, new[] { asset }, TodayUtc(), ct);
                return AssetOperationResult<AssetResponse>.Ok(unchanged[0]);
            }

            _dbContext.AssetLifecycleHistories.Add(AssetLifecycleHistory.Record(
                auth.TenantId, asset.Id, auth.ActorUserId, AssetLifecycleAction.MetadataUpdated,
                asset.Status, asset.Status, asset.SiteId, asset.BuildingId, asset.FloorId, asset.FacilityUnitId,
                asset.SiteId, asset.BuildingId, asset.FloorId, asset.FacilityUnitId,
                "Metadata updated", now, asset.Version, correlationId));
            _dbContext.TenantAuditEvents.Add(TenantAuditEvent.Create(
                auth.TenantId, auth.ActorUserId, "AssetUpdated", asset.Status.ToString(), asset.Status.ToString(),
                $"Updated asset {asset.Id} ({asset.AssetTag}) v{asset.Version}", now));

            await _dbContext.SaveChangesAsync(ct);
            var mapped = await MapAssetsAsync(auth.TenantId, new[] { asset }, TodayUtc(), ct);
            return AssetOperationResult<AssetResponse>.Ok(mapped[0]);
        }, ct);
    }

    public async Task<AssetOperationResult<AssetResponse>> ChangeAssetStatusAsync(
        Guid assetId,
        ChangeAssetStatusRequest request,
        string? correlationId = null,
        CancellationToken ct = default)
    {
        var auth = await AuthorizeAsync<AssetResponse>(PermissionCatalog.Tenant.AssetsManage, ct);
        if (!auth.Allowed) return auth.Error!;

        return await ExecuteMutationAsync(auth.TenantId, async () =>
        {
            var asset = await _dbContext.Assets.FirstOrDefaultAsync(a => a.TenantId == auth.TenantId && a.Id == assetId, ct);
            if (asset is null) return AssetOperationResult<AssetResponse>.NotFound("Asset was not found.");
            if (!await HasSiteAccessAsync(auth.Context, asset.SiteId, ct))
                return AssetOperationResult<AssetResponse>.Forbidden("You do not have site access for this asset.", "SITE_ACCESS_DENIED");
            if (asset.Version != request.ExpectedVersion)
                return AssetOperationResult<AssetResponse>.Conflict("Asset was modified concurrently.", "CONCURRENCY_CONFLICT");

            var hasActiveWorkOrders = await _dbContext.WorkOrders.AsNoTracking()
                .AnyAsync(w => w.TenantId == auth.TenantId && w.AssetId == assetId && w.Status != WorkOrderStatus.Closed && w.Status != WorkOrderStatus.Cancelled, ct);
            if (hasActiveWorkOrders)
                return AssetOperationResult<AssetResponse>.Conflict("Cannot archive an asset that still has active work orders.", "ACTIVE_WORK_ORDERS_EXIST");

            var previousStatus = asset.Status;
            var now = _timeProvider.GetUtcNow().UtcDateTime;
            if (!asset.ChangeStatus(request.TargetStatus, now))
            {
                var unchanged = await MapAssetsAsync(auth.TenantId, new[] { asset }, TodayUtc(), ct);
                return AssetOperationResult<AssetResponse>.Ok(unchanged[0]);
            }

            _dbContext.AssetLifecycleHistories.Add(AssetLifecycleHistory.Record(
                auth.TenantId, asset.Id, auth.ActorUserId, AssetLifecycleAction.StatusChanged,
                previousStatus, asset.Status, asset.SiteId, asset.BuildingId, asset.FloorId, asset.FacilityUnitId,
                asset.SiteId, asset.BuildingId, asset.FloorId, asset.FacilityUnitId,
                request.Reason, now, asset.Version, correlationId));
            _dbContext.TenantAuditEvents.Add(TenantAuditEvent.Create(
                auth.TenantId, auth.ActorUserId, "AssetStatusChanged", previousStatus.ToString(), asset.Status.ToString(),
                $"Changed asset {asset.Id} ({asset.AssetTag}) status {previousStatus} -> {asset.Status} v{asset.Version}", now));

            await _dbContext.SaveChangesAsync(ct);
            var mapped = await MapAssetsAsync(auth.TenantId, new[] { asset }, TodayUtc(), ct);
            return AssetOperationResult<AssetResponse>.Ok(mapped[0]);
        }, ct);
    }

    public async Task<AssetOperationResult<AssetResponse>> MoveAssetLocationAsync(
        Guid assetId,
        MoveAssetLocationRequest request,
        string? correlationId = null,
        CancellationToken ct = default)
    {
        var auth = await AuthorizeAsync<AssetResponse>(PermissionCatalog.Tenant.AssetsManage, ct);
        if (!auth.Allowed) return auth.Error!;

        return await ExecuteMutationAsync(auth.TenantId, async () =>
        {
            var asset = await _dbContext.Assets.FirstOrDefaultAsync(a => a.TenantId == auth.TenantId && a.Id == assetId, ct);
            if (asset is null) return AssetOperationResult<AssetResponse>.NotFound("Asset was not found.");
            if (!await HasSiteAccessAsync(auth.Context, asset.SiteId, ct))
                return AssetOperationResult<AssetResponse>.Forbidden("You do not have site access for this asset.", "SITE_ACCESS_DENIED");
            if (!await HasSiteAccessAsync(auth.Context, request.SiteId, ct))
                return AssetOperationResult<AssetResponse>.Forbidden("You do not have site access for the destination site.", "SITE_ACCESS_DENIED");
            if (asset.Version != request.ExpectedVersion)
                return AssetOperationResult<AssetResponse>.Conflict("Asset was modified concurrently.", "CONCURRENCY_CONFLICT");

            var hasActiveWorkOrders = await _dbContext.WorkOrders.AsNoTracking()
                .AnyAsync(w => w.TenantId == auth.TenantId && w.AssetId == assetId && w.Status != WorkOrderStatus.Closed && w.Status != WorkOrderStatus.Cancelled, ct);
            if (hasActiveWorkOrders)
                return AssetOperationResult<AssetResponse>.Conflict("Cannot archive an asset that still has active work orders.", "ACTIVE_WORK_ORDERS_EXIST");

            var locCheck = await ValidateActiveLocationAsync<AssetResponse>(
                auth.TenantId, request.SiteId, request.BuildingId, request.FloorId, request.FacilityUnitId, ct);
            if (locCheck is not null) return locCheck;

            var prevSite = asset.SiteId;
            var prevBld = asset.BuildingId;
            var prevFlr = asset.FloorId;
            var prevUnit = asset.FacilityUnitId;
            var now = _timeProvider.GetUtcNow().UtcDateTime;

            if (!asset.MoveLocation(request.SiteId, request.BuildingId, request.FloorId, request.FacilityUnitId, now))
            {
                var unchanged = await MapAssetsAsync(auth.TenantId, new[] { asset }, TodayUtc(), ct);
                return AssetOperationResult<AssetResponse>.Ok(unchanged[0]);
            }

            _dbContext.AssetLifecycleHistories.Add(AssetLifecycleHistory.Record(
                auth.TenantId, asset.Id, auth.ActorUserId, AssetLifecycleAction.LocationChanged,
                asset.Status, asset.Status, prevSite, prevBld, prevFlr, prevUnit,
                asset.SiteId, asset.BuildingId, asset.FloorId, asset.FacilityUnitId,
                request.Reason, now, asset.Version, correlationId));
            _dbContext.TenantAuditEvents.Add(TenantAuditEvent.Create(
                auth.TenantId, auth.ActorUserId, "AssetLocationChanged", asset.Status.ToString(), asset.Status.ToString(),
                $"Moved asset {asset.Id} ({asset.AssetTag}) to site {asset.SiteId} v{asset.Version}", now));

            await _dbContext.SaveChangesAsync(ct);
            var mapped = await MapAssetsAsync(auth.TenantId, new[] { asset }, TodayUtc(), ct);
            return AssetOperationResult<AssetResponse>.Ok(mapped[0]);
        }, ct);
    }

    public async Task<AssetOperationResult<AssetResponse>> ArchiveAssetAsync(
        Guid assetId,
        AssetLifecycleActionRequest request,
        string? correlationId = null,
        CancellationToken ct = default)
    {
        var auth = await AuthorizeAsync<AssetResponse>(PermissionCatalog.Tenant.AssetsManage, ct);
        if (!auth.Allowed) return auth.Error!;

        return await ExecuteMutationAsync(auth.TenantId, async () =>
        {
            var asset = await _dbContext.Assets.FirstOrDefaultAsync(a => a.TenantId == auth.TenantId && a.Id == assetId, ct);
            if (asset is null) return AssetOperationResult<AssetResponse>.NotFound("Asset was not found.");
            if (!await HasSiteAccessAsync(auth.Context, asset.SiteId, ct))
                return AssetOperationResult<AssetResponse>.Forbidden("You do not have site access for this asset.", "SITE_ACCESS_DENIED");
            if (asset.Version != request.ExpectedVersion)
                return AssetOperationResult<AssetResponse>.Conflict("Asset was modified concurrently.", "CONCURRENCY_CONFLICT");

            var hasActiveWorkOrders = await _dbContext.WorkOrders.AsNoTracking()
                .AnyAsync(w => w.TenantId == auth.TenantId && w.AssetId == assetId && w.Status != WorkOrderStatus.Closed && w.Status != WorkOrderStatus.Cancelled, ct);
            if (hasActiveWorkOrders)
                return AssetOperationResult<AssetResponse>.Conflict("Cannot archive an asset that still has active work orders.", "ACTIVE_WORK_ORDERS_EXIST");

            var prevStatus = asset.Status;
            var now = _timeProvider.GetUtcNow().UtcDateTime;
            asset.Archive(now);

            _dbContext.AssetLifecycleHistories.Add(AssetLifecycleHistory.Record(
                auth.TenantId, asset.Id, auth.ActorUserId, AssetLifecycleAction.Archived,
                prevStatus, asset.Status, asset.SiteId, asset.BuildingId, asset.FloorId, asset.FacilityUnitId,
                asset.SiteId, asset.BuildingId, asset.FloorId, asset.FacilityUnitId,
                request.Reason, now, asset.Version, correlationId));
            _dbContext.TenantAuditEvents.Add(TenantAuditEvent.Create(
                auth.TenantId, auth.ActorUserId, "AssetArchived", prevStatus.ToString(), AssetStatus.Archived.ToString(),
                $"Archived asset {asset.Id} ({asset.AssetTag}) v{asset.Version}", now));

            await _dbContext.SaveChangesAsync(ct);
            var mapped = await MapAssetsAsync(auth.TenantId, new[] { asset }, TodayUtc(), ct);
            return AssetOperationResult<AssetResponse>.Ok(mapped[0]);
        }, ct);
    }

    public async Task<AssetOperationResult<AssetResponse>> RestoreAssetAsync(
        Guid assetId,
        AssetLifecycleActionRequest request,
        string? correlationId = null,
        CancellationToken ct = default)
    {
        var auth = await AuthorizeAsync<AssetResponse>(PermissionCatalog.Tenant.AssetsManage, ct);
        if (!auth.Allowed) return auth.Error!;

        return await ExecuteMutationAsync(auth.TenantId, async () =>
        {
            var asset = await _dbContext.Assets.FirstOrDefaultAsync(a => a.TenantId == auth.TenantId && a.Id == assetId, ct);
            if (asset is null) return AssetOperationResult<AssetResponse>.NotFound("Asset was not found.");
            if (!await HasSiteAccessAsync(auth.Context, asset.SiteId, ct))
                return AssetOperationResult<AssetResponse>.Forbidden("You do not have site access for this asset.", "SITE_ACCESS_DENIED");
            if (asset.Version != request.ExpectedVersion)
                return AssetOperationResult<AssetResponse>.Conflict("Asset was modified concurrently.", "CONCURRENCY_CONFLICT");

            var hasActiveWorkOrders = await _dbContext.WorkOrders.AsNoTracking()
                .AnyAsync(w => w.TenantId == auth.TenantId && w.AssetId == assetId && w.Status != WorkOrderStatus.Closed && w.Status != WorkOrderStatus.Cancelled, ct);
            if (hasActiveWorkOrders)
                return AssetOperationResult<AssetResponse>.Conflict("Cannot archive an asset that still has active work orders.", "ACTIVE_WORK_ORDERS_EXIST");

            var catCheck = await ValidateActiveCategoryAsync<AssetResponse>(auth.TenantId, asset.CategoryId, ct);
            if (catCheck is not null) return catCheck;

            var locCheck = await ValidateActiveLocationAsync<AssetResponse>(
                auth.TenantId, asset.SiteId, asset.BuildingId, asset.FloorId, asset.FacilityUnitId, ct);
            if (locCheck is not null) return locCheck;

            var prevStatus = asset.Status;
            var now = _timeProvider.GetUtcNow().UtcDateTime;
            asset.Restore(now);

            _dbContext.AssetLifecycleHistories.Add(AssetLifecycleHistory.Record(
                auth.TenantId, asset.Id, auth.ActorUserId, AssetLifecycleAction.Restored,
                prevStatus, asset.Status, asset.SiteId, asset.BuildingId, asset.FloorId, asset.FacilityUnitId,
                asset.SiteId, asset.BuildingId, asset.FloorId, asset.FacilityUnitId,
                request.Reason, now, asset.Version, correlationId));
            _dbContext.TenantAuditEvents.Add(TenantAuditEvent.Create(
                auth.TenantId, auth.ActorUserId, "AssetRestored", prevStatus.ToString(), asset.Status.ToString(),
                $"Restored asset {asset.Id} ({asset.AssetTag}) v{asset.Version}", now));

            await _dbContext.SaveChangesAsync(ct);
            var mapped = await MapAssetsAsync(auth.TenantId, new[] { asset }, TodayUtc(), ct);
            return AssetOperationResult<AssetResponse>.Ok(mapped[0]);
        }, ct);
    }

    public async Task<AssetOperationResult<PagedResult<AssetLifecycleHistoryResponse>>> ListAssetHistoryAsync(
        Guid assetId,
        int page = 1,
        int pageSize = 25,
        CancellationToken ct = default)
    {
        var auth = await AuthorizeAsync<PagedResult<AssetLifecycleHistoryResponse>>(PermissionCatalog.Tenant.AssetsRead, ct);
        if (!auth.Allowed) return auth.Error!;

        var asset = await _dbContext.Assets.AsNoTracking()
            .Where(a => a.TenantId == auth.TenantId && a.Id == assetId)
            .Select(a => new { a.Id, a.SiteId })
            .FirstOrDefaultAsync(ct);
        if (asset is null) return AssetOperationResult<PagedResult<AssetLifecycleHistoryResponse>>.NotFound("Asset was not found.");
        if (!await HasSiteAccessAsync(auth.Context, asset.SiteId, ct))
            return AssetOperationResult<PagedResult<AssetLifecycleHistoryResponse>>.Forbidden("You do not have site access for this asset.", "SITE_ACCESS_DENIED");

        var (normPage, normSize) = NormalizePaging(page, pageSize);
        var q = _dbContext.AssetLifecycleHistories.AsNoTracking()
            .Where(h => h.TenantId == auth.TenantId && h.AssetId == assetId)
            .OrderByDescending(h => h.OccurredAtUtc)
            .ThenByDescending(h => h.ResultingVersion);

        var total = await q.CountAsync(ct);
        var items = await q.Skip((normPage - 1) * normSize).Take(normSize)
            .Select(h => new AssetLifecycleHistoryResponse(
                h.Id, h.TenantId, h.AssetId, h.ActorUserId, h.Action.ToString(),
                h.PreviousStatus.HasValue ? h.PreviousStatus.Value.ToString() : null,
                h.ResultingStatus.ToString(),
                h.PreviousSiteId, h.PreviousBuildingId, h.PreviousFloorId, h.PreviousFacilityUnitId,
                h.ResultingSiteId, h.ResultingBuildingId, h.ResultingFloorId, h.ResultingFacilityUnitId,
                h.Reason, h.OccurredAtUtc, h.ResultingVersion, h.CorrelationId))
            .ToListAsync(ct);

        return AssetOperationResult<PagedResult<AssetLifecycleHistoryResponse>>.Ok(
            new PagedResult<AssetLifecycleHistoryResponse>(items, normPage, normSize, total));
    }

    // =========================================================================
    // VALIDATION & MAPPING HELPERS
    // =========================================================================

    private async Task<AssetOperationResult<T>?> ValidateActiveCategoryAsync<T>(Guid tenantId, Guid categoryId, CancellationToken ct)
    {
        var category = await _dbContext.AssetCategories.AsNoTracking()
            .FirstOrDefaultAsync(c => c.TenantId == tenantId && c.Id == categoryId, ct);
        if (category is null)
            return AssetOperationResult<T>.NotFound("Asset category was not found.", "CATEGORY_NOT_FOUND");
        if (category.Status != AssetCategoryStatus.Active)
            return AssetOperationResult<T>.Conflict("Cannot use an archived asset category.", "CATEGORY_ARCHIVED");
        return null;
    }

    private async Task<AssetOperationResult<T>?> ValidateActiveLocationAsync<T>(
        Guid tenantId,
        Guid siteId,
        Guid? buildingId,
        Guid? floorId,
        Guid? facilityUnitId,
        CancellationToken ct)
    {
        Asset.ValidateLocationHierarchy(siteId, buildingId, floorId, facilityUnitId);

        var site = await _dbContext.Sites.AsNoTracking()
            .FirstOrDefaultAsync(s => s.TenantId == tenantId && s.Id == siteId, ct);
        if (site is null) return AssetOperationResult<T>.NotFound("Site was not found.", "SITE_NOT_FOUND");
        if (site.Status != FacilityLifecycleStatus.Active)
            return AssetOperationResult<T>.Conflict("Cannot assign an asset to an archived site.", "LOCATION_ARCHIVED");

        if (buildingId.HasValue)
        {
            var building = await _dbContext.Buildings.AsNoTracking()
                .FirstOrDefaultAsync(b => b.TenantId == tenantId && b.Id == buildingId.Value && b.SiteId == siteId, ct);
            if (building is null) return AssetOperationResult<T>.NotFound("Building was not found in the specified site.", "BUILDING_NOT_FOUND");
            if (building.Status != FacilityLifecycleStatus.Active)
                return AssetOperationResult<T>.Conflict("Cannot assign an asset to an archived building.", "LOCATION_ARCHIVED");
        }

        if (floorId.HasValue)
        {
            var floor = await _dbContext.Floors.AsNoTracking()
                .FirstOrDefaultAsync(f => f.TenantId == tenantId && f.Id == floorId.Value && f.BuildingId == buildingId!.Value && f.SiteId == siteId, ct);
            if (floor is null) return AssetOperationResult<T>.NotFound("Floor was not found in the specified building.", "FLOOR_NOT_FOUND");
            if (floor.Status != FacilityLifecycleStatus.Active)
                return AssetOperationResult<T>.Conflict("Cannot assign an asset to an archived floor.", "LOCATION_ARCHIVED");
        }

        if (facilityUnitId.HasValue)
        {
            var unit = await _dbContext.FacilityUnits.AsNoTracking()
                .FirstOrDefaultAsync(u => u.TenantId == tenantId && u.Id == facilityUnitId.Value && u.FloorId == floorId!.Value && u.BuildingId == buildingId!.Value && u.SiteId == siteId, ct);
            if (unit is null) return AssetOperationResult<T>.NotFound("Facility unit was not found on the specified floor.", "UNIT_NOT_FOUND");
            if (unit.Status != FacilityLifecycleStatus.Active)
                return AssetOperationResult<T>.Conflict("Cannot assign an asset to an archived facility unit.", "LOCATION_ARCHIVED");
        }

        return null;
    }

    private async Task<List<AssetResponse>> MapAssetsAsync(
        Guid tenantId,
        IReadOnlyList<Asset> assets,
        DateOnly todayUtc,
        CancellationToken ct)
    {
        if (assets.Count == 0) return new List<AssetResponse>();

        var catIds = assets.Select(a => a.CategoryId).Distinct().ToList();
        var siteIds = assets.Select(a => a.SiteId).Distinct().ToList();
        var bldIds = assets.Where(a => a.BuildingId.HasValue).Select(a => a.BuildingId!.Value).Distinct().ToList();
        var flrIds = assets.Where(a => a.FloorId.HasValue).Select(a => a.FloorId!.Value).Distinct().ToList();
        var unitIds = assets.Where(a => a.FacilityUnitId.HasValue).Select(a => a.FacilityUnitId!.Value).Distinct().ToList();

        var cats = await _dbContext.AssetCategories.AsNoTracking()
            .Where(c => c.TenantId == tenantId && catIds.Contains(c.Id))
            .ToDictionaryAsync(c => c.Id, ct);
        var sites = await _dbContext.Sites.AsNoTracking()
            .Where(s => s.TenantId == tenantId && siteIds.Contains(s.Id))
            .ToDictionaryAsync(s => s.Id, ct);
        var blds = bldIds.Count == 0 ? new Dictionary<Guid, Building>() :
            await _dbContext.Buildings.AsNoTracking().Where(b => b.TenantId == tenantId && bldIds.Contains(b.Id)).ToDictionaryAsync(b => b.Id, ct);
        var flrs = flrIds.Count == 0 ? new Dictionary<Guid, Floor>() :
            await _dbContext.Floors.AsNoTracking().Where(f => f.TenantId == tenantId && flrIds.Contains(f.Id)).ToDictionaryAsync(f => f.Id, ct);
        var units = unitIds.Count == 0 ? new Dictionary<Guid, FacilityUnit>() :
            await _dbContext.FacilityUnits.AsNoTracking().Where(u => u.TenantId == tenantId && unitIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, ct);

        return assets.Select(a =>
        {
            cats.TryGetValue(a.CategoryId, out var cat);
            sites.TryGetValue(a.SiteId, out var site);
            Building? bld = a.BuildingId.HasValue && blds.TryGetValue(a.BuildingId.Value, out var bVal) ? bVal : null;
            Floor? flr = a.FloorId.HasValue && flrs.TryGetValue(a.FloorId.Value, out var fVal) ? fVal : null;
            FacilityUnit? unit = a.FacilityUnitId.HasValue && units.TryGetValue(a.FacilityUnitId.Value, out var uVal) ? uVal : null;

            return new AssetResponse(
                a.Id, a.TenantId, a.CategoryId, cat?.Code ?? string.Empty, cat?.Name ?? string.Empty,
                a.AssetTag, a.Name, a.Description, a.Manufacturer, a.ModelNumber, a.SerialNumber,
                a.SiteId, site?.Code ?? string.Empty, site?.Name ?? string.Empty,
                a.BuildingId, bld?.Code, bld?.Name,
                a.FloorId, flr?.Code, flr?.Name,
                a.FacilityUnitId, unit?.Code, unit?.Name,
                a.PurchaseDate, a.InstallationDate, a.WarrantyStartDate, a.WarrantyEndDate,
                a.WarrantyProvider, a.WarrantyNotes, a.GetWarrantyStatus(todayUtc).ToString(),
                a.Status.ToString(), a.ArchivedAtUtc, a.CreatedAtUtc, a.UpdatedAtUtc, a.Version);
        }).ToList();
    }

    private static AssetCategoryResponse MapCategory(AssetCategory c) => new(
        c.Id, c.TenantId, c.Code, c.Name, c.Description,
        c.Status.ToString(), c.ArchivedAtUtc, c.CreatedAtUtc, c.UpdatedAtUtc, c.Version);
}

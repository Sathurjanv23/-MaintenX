namespace MaintenX.Api.Application.Inventory.Services;

using System.Data;
using MaintenX.Api.Application.Authorization.Contracts;
using MaintenX.Api.Application.Authorization.Services;
using MaintenX.Api.Application.Inventory.Contracts;
using MaintenX.Api.Application.WorkOrders.Services;
using MaintenX.Api.Domain.Authorization;
using MaintenX.Api.Domain.Inventory;
using MaintenX.Api.Domain.Tenants;
using MaintenX.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

public interface IInventoryService
{
    Task<InventoryOperationResult<SparePartDto>> CreatePartAsync(CreateSparePartRequest req, CancellationToken ct = default);
    Task<InventoryOperationResult<PagedInventoryResponse<SparePartDto>>> ListPartsAsync(string? search, bool includeArchived = false, int page = 1, int pageSize = 50, CancellationToken ct = default);
    Task<InventoryOperationResult<SparePartDto>> ArchivePartAsync(Guid partId, CancellationToken ct = default);
    Task<InventoryOperationResult<InventoryStoreDto>> CreateStoreAsync(CreateInventoryStoreRequest req, CancellationToken ct = default);
    Task<InventoryOperationResult<PagedInventoryResponse<InventoryStoreDto>>> ListStoresAsync(Guid? siteId = null, int page = 1, int pageSize = 50, CancellationToken ct = default);
    Task<InventoryOperationResult<PagedInventoryResponse<InventoryBalanceDto>>> ListBalancesAsync(Guid? storeId = null, Guid? partId = null, int page = 1, int pageSize = 50, CancellationToken ct = default);
    Task<InventoryOperationResult<PagedInventoryResponse<InventoryMovementDto>>> ListMovementsAsync(Guid? storeId = null, Guid? partId = null, Guid? workOrderId = null, int page = 1, int pageSize = 50, CancellationToken ct = default);
    Task<InventoryOperationResult<InventoryMovementDto>> ReceiveStockAsync(ReceiveStockRequest req, CancellationToken ct = default);
    Task<InventoryOperationResult<InventoryMovementDto>> AdjustStockAsync(AdjustStockRequest req, CancellationToken ct = default);
    Task<InventoryOperationResult<TransferStockResponse>> TransferStockAsync(TransferStockRequest req, CancellationToken ct = default);
}

public sealed class InventoryService : IInventoryService
{
    private readonly MaintenXDbContext _dbContext;
    private readonly ITenantPermissionEvaluator _permissionEvaluator;
    private readonly ISiteAccessEvaluator _siteAccessEvaluator;
    private readonly TimeProvider _timeProvider;

    public InventoryService(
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

    public async Task<InventoryOperationResult<SparePartDto>> CreatePartAsync(CreateSparePartRequest req, CancellationToken ct = default)
    {
        var auth = await _permissionEvaluator.EvaluateAsync(PermissionCatalog.Tenant.InventoryManage, cancellationToken: ct);
        if (!auth.IsAllowed) return FailAuth<SparePartDto>(auth);

        var tenantId = auth.TenantId!.Value;
        var now = _timeProvider.GetUtcNow().UtcDateTime;

        SparePart part;
        try
        {
            part = SparePart.Create(tenantId, req.Sku, req.Name, req.Description, req.UnitOfMeasure, req.UnitCost, req.ReorderPoint, now);
        }
        catch (Exception ex) when (ex is ArgumentException or ArgumentOutOfRangeException)
        {
            return InventoryOperationResult<SparePartDto>.Fail(InventoryOperationErrorKind.Validation, "INVALID_PART", ex.Message);
        }

        var exists = await _dbContext.SpareParts.AsNoTracking().AnyAsync(p => p.TenantId == tenantId && p.Sku == part.Sku, ct);
        if (exists)
        {
            return InventoryOperationResult<SparePartDto>.Fail(InventoryOperationErrorKind.Conflict, "DUPLICATE_SKU", $"SKU '{part.Sku}' already exists.");
        }

        _dbContext.SpareParts.Add(part);
        _dbContext.TenantAuditEvents.Add(TenantAuditEvent.Create(
            tenantId, auth.UserId!.Value, "SparePartCreated", "None", part.Status.ToString(), $"SKU={part.Sku}", now));
        await _dbContext.SaveChangesAsync(ct);

        return InventoryOperationResult<SparePartDto>.Success(ToDto(part));
    }

    public async Task<InventoryOperationResult<PagedInventoryResponse<SparePartDto>>> ListPartsAsync(
        string? search, bool includeArchived = false, int page = 1, int pageSize = 50, CancellationToken ct = default)
    {
        var auth = await _permissionEvaluator.EvaluateAsync(PermissionCatalog.Tenant.InventoryRead, cancellationToken: ct);
        if (!auth.IsAllowed) return FailAuth<PagedInventoryResponse<SparePartDto>>(auth);

        var tenantId = auth.TenantId!.Value;
        var p = Math.Max(1, page);
        var ps = Math.Clamp(pageSize, 1, 100);

        var query = _dbContext.SpareParts.AsNoTracking().Where(x => x.TenantId == tenantId);
        if (!includeArchived) query = query.Where(x => x.Status == SparePartStatus.Active);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim().ToUpperInvariant();
            query = query.Where(x => x.Sku.Contains(term) || x.Name.ToUpper().Contains(term));
        }

        var total = await query.CountAsync(ct);
        var items = await query.OrderBy(x => x.Sku).Skip((p - 1) * ps).Take(ps).Select(x => ToDto(x)).ToListAsync(ct);
        return InventoryOperationResult<PagedInventoryResponse<SparePartDto>>.Success(new(items, total, p, ps));
    }

    public async Task<InventoryOperationResult<SparePartDto>> ArchivePartAsync(Guid partId, CancellationToken ct = default)
    {
        var auth = await _permissionEvaluator.EvaluateAsync(PermissionCatalog.Tenant.InventoryManage, cancellationToken: ct);
        if (!auth.IsAllowed) return FailAuth<SparePartDto>(auth);

        var tenantId = auth.TenantId!.Value;
        var part = await _dbContext.SpareParts.FirstOrDefaultAsync(p => p.TenantId == tenantId && p.Id == partId, ct);
        if (part is null) return InventoryOperationResult<SparePartDto>.Fail(InventoryOperationErrorKind.NotFound, "PART_NOT_FOUND", "Spare part not found.");

        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var prev = part.Status.ToString();
        part.Archive(now);
        _dbContext.TenantAuditEvents.Add(TenantAuditEvent.Create(
            tenantId, auth.UserId!.Value, "SparePartArchived", prev, part.Status.ToString(), $"SKU={part.Sku}", now));
        await _dbContext.SaveChangesAsync(ct);
        return InventoryOperationResult<SparePartDto>.Success(ToDto(part));
    }

    public async Task<InventoryOperationResult<InventoryStoreDto>> CreateStoreAsync(CreateInventoryStoreRequest req, CancellationToken ct = default)
    {
        var auth = await _permissionEvaluator.EvaluateAsync(PermissionCatalog.Tenant.InventoryManage, cancellationToken: ct);
        if (!auth.IsAllowed) return FailAuth<InventoryStoreDto>(auth);

        var tenantId = auth.TenantId!.Value;
        if (!await _siteAccessEvaluator.HasSiteAccessAsync(tenantId, auth.MembershipId!.Value, auth.TenantRole!.Value, req.SiteId, ct))
        {
            return InventoryOperationResult<InventoryStoreDto>.Fail(InventoryOperationErrorKind.Forbidden, "SITE_ACCESS_DENIED", "Site access denied.");
        }

        var site = await _dbContext.Sites.AsNoTracking().FirstOrDefaultAsync(s => s.TenantId == tenantId && s.Id == req.SiteId, ct);
        if (site is null) return InventoryOperationResult<InventoryStoreDto>.Fail(InventoryOperationErrorKind.NotFound, "SITE_NOT_FOUND", "Site not found.");

        var now = _timeProvider.GetUtcNow().UtcDateTime;
        InventoryStore store;
        try
        {
            store = InventoryStore.Create(tenantId, req.SiteId, req.Code, req.Name, req.Description, now);
        }
        catch (ArgumentException ex)
        {
            return InventoryOperationResult<InventoryStoreDto>.Fail(InventoryOperationErrorKind.Validation, "INVALID_STORE", ex.Message);
        }

        if (await _dbContext.InventoryStores.AsNoTracking().AnyAsync(s => s.TenantId == tenantId && s.Code == store.Code, ct))
        {
            return InventoryOperationResult<InventoryStoreDto>.Fail(InventoryOperationErrorKind.Conflict, "DUPLICATE_STORE_CODE", $"Store code '{store.Code}' already exists.");
        }

        _dbContext.InventoryStores.Add(store);
        await _dbContext.SaveChangesAsync(ct);

        return InventoryOperationResult<InventoryStoreDto>.Success(new InventoryStoreDto(
            store.Id, store.SiteId, site.Code, site.Name, store.Code, store.Name, store.Description, store.Status, store.CreatedAtUtc, store.Version));
    }

    public async Task<InventoryOperationResult<PagedInventoryResponse<InventoryStoreDto>>> ListStoresAsync(
        Guid? siteId = null, int page = 1, int pageSize = 50, CancellationToken ct = default)
    {
        var auth = await _permissionEvaluator.EvaluateAsync(PermissionCatalog.Tenant.InventoryRead, cancellationToken: ct);
        if (!auth.IsAllowed) return FailAuth<PagedInventoryResponse<InventoryStoreDto>>(auth);

        var tenantId = auth.TenantId!.Value;
        var allowedSites = await _siteAccessEvaluator.GetAuthorizedSiteIdsAsync(tenantId, auth.MembershipId!.Value, auth.TenantRole!.Value, ct);
        if (siteId.HasValue && allowedSites is not null && !allowedSites.Contains(siteId.Value))
        {
            return InventoryOperationResult<PagedInventoryResponse<InventoryStoreDto>>.Fail(InventoryOperationErrorKind.Forbidden, "SITE_ACCESS_DENIED", "Site access denied.");
        }

        var query = from s in _dbContext.InventoryStores.AsNoTracking()
                    join site in _dbContext.Sites.AsNoTracking() on new { s.TenantId, s.SiteId } equals new { site.TenantId, SiteId = site.Id }
                    where s.TenantId == tenantId
                    select new { s, site };

        if (siteId.HasValue) query = query.Where(x => x.s.SiteId == siteId.Value);
        else if (allowedSites is not null)
        {
            var ids = allowedSites.ToList();
            query = query.Where(x => ids.Contains(x.s.SiteId));
        }

        var p = Math.Max(1, page);
        var ps = Math.Clamp(pageSize, 1, 100);
        var total = await query.CountAsync(ct);
        var items = await query.OrderBy(x => x.s.Code).Skip((p - 1) * ps).Take(ps)
            .Select(x => new InventoryStoreDto(
                x.s.Id, x.s.SiteId, x.site.Code, x.site.Name, x.s.Code, x.s.Name, x.s.Description, x.s.Status, x.s.CreatedAtUtc, x.s.Version))
            .ToListAsync(ct);

        return InventoryOperationResult<PagedInventoryResponse<InventoryStoreDto>>.Success(new(items, total, p, ps));
    }

    public async Task<InventoryOperationResult<PagedInventoryResponse<InventoryBalanceDto>>> ListBalancesAsync(
        Guid? storeId = null, Guid? partId = null, int page = 1, int pageSize = 50, CancellationToken ct = default)
    {
        var auth = await _permissionEvaluator.EvaluateAsync(PermissionCatalog.Tenant.InventoryRead, cancellationToken: ct);
        if (!auth.IsAllowed) return FailAuth<PagedInventoryResponse<InventoryBalanceDto>>(auth);

        var tenantId = auth.TenantId!.Value;
        var allowedSites = await _siteAccessEvaluator.GetAuthorizedSiteIdsAsync(tenantId, auth.MembershipId!.Value, auth.TenantRole!.Value, ct);

        var query = from b in _dbContext.InventoryStockBalances.AsNoTracking()
                    join s in _dbContext.InventoryStores.AsNoTracking() on new { b.TenantId, b.StoreId } equals new { s.TenantId, StoreId = s.Id }
                    join part in _dbContext.SpareParts.AsNoTracking() on new { b.TenantId, b.PartId } equals new { part.TenantId, PartId = part.Id }
                    where b.TenantId == tenantId
                    select new { b, s, part };

        if (allowedSites is not null)
        {
            var ids = allowedSites.ToList();
            query = query.Where(x => ids.Contains(x.s.SiteId));
        }
        if (storeId.HasValue) query = query.Where(x => x.b.StoreId == storeId.Value);
        if (partId.HasValue) query = query.Where(x => x.b.PartId == partId.Value);

        var p = Math.Max(1, page);
        var ps = Math.Clamp(pageSize, 1, 100);
        var total = await query.CountAsync(ct);
        var items = await query.OrderBy(x => x.s.Code).ThenBy(x => x.part.Sku).Skip((p - 1) * ps).Take(ps)
            .Select(x => new InventoryBalanceDto(
                x.b.Id, x.b.StoreId, x.s.Code, x.s.SiteId, x.b.PartId, x.part.Sku, x.part.Name,
                x.part.UnitOfMeasure, x.part.UnitCost, x.b.OnHandQuantity, x.b.ReservedQuantity,
                x.b.OnHandQuantity - x.b.ReservedQuantity, x.part.ReorderPoint, x.b.UpdatedAtUtc, x.b.Version))
            .ToListAsync(ct);

        return InventoryOperationResult<PagedInventoryResponse<InventoryBalanceDto>>.Success(new(items, total, p, ps));
    }

    public async Task<InventoryOperationResult<PagedInventoryResponse<InventoryMovementDto>>> ListMovementsAsync(
        Guid? storeId = null, Guid? partId = null, Guid? workOrderId = null, int page = 1, int pageSize = 50, CancellationToken ct = default)
    {
        var auth = await _permissionEvaluator.EvaluateAsync(PermissionCatalog.Tenant.InventoryRead, cancellationToken: ct);
        if (!auth.IsAllowed) return FailAuth<PagedInventoryResponse<InventoryMovementDto>>(auth);

        var tenantId = auth.TenantId!.Value;
        var allowedSites = await _siteAccessEvaluator.GetAuthorizedSiteIdsAsync(tenantId, auth.MembershipId!.Value, auth.TenantRole!.Value, ct);

        var query = from m in _dbContext.InventoryMovements.AsNoTracking()
                    join s in _dbContext.InventoryStores.AsNoTracking() on new { m.TenantId, m.StoreId } equals new { s.TenantId, StoreId = s.Id }
                    join part in _dbContext.SpareParts.AsNoTracking() on new { m.TenantId, m.PartId } equals new { part.TenantId, PartId = part.Id }
                    where m.TenantId == tenantId
                    select new { m, s, part };

        if (allowedSites is not null)
        {
            var ids = allowedSites.ToList();
            query = query.Where(x => ids.Contains(x.s.SiteId));
        }
        if (storeId.HasValue) query = query.Where(x => x.m.StoreId == storeId.Value);
        if (partId.HasValue) query = query.Where(x => x.m.PartId == partId.Value);
        if (workOrderId.HasValue) query = query.Where(x => x.m.WorkOrderId == workOrderId.Value);

        var p = Math.Max(1, page);
        var ps = Math.Clamp(pageSize, 1, 100);
        var total = await query.CountAsync(ct);
        var items = await query.OrderByDescending(x => x.m.CreatedAtUtc).Skip((p - 1) * ps).Take(ps)
            .Select(x => ToMovementDto(x.m, x.s.Code, x.part.Sku))
            .ToListAsync(ct);

        return InventoryOperationResult<PagedInventoryResponse<InventoryMovementDto>>.Success(new(items, total, p, ps));
    }

    public async Task<InventoryOperationResult<InventoryMovementDto>> ReceiveStockAsync(ReceiveStockRequest req, CancellationToken ct = default)
    {
        if (req.Quantity <= 0m || string.IsNullOrWhiteSpace(req.IdempotencyKey))
        {
            return InventoryOperationResult<InventoryMovementDto>.Fail(InventoryOperationErrorKind.Validation, "INVALID_REQUEST", "Positive quantity and idempotency key are required.");
        }

        var auth = await _permissionEvaluator.EvaluateAsync(PermissionCatalog.Tenant.InventoryManage, cancellationToken: ct);
        if (!auth.IsAllowed) return FailAuth<InventoryMovementDto>(auth);

        var tenantId = auth.TenantId!.Value;
        var store = await _dbContext.InventoryStores.AsNoTracking().FirstOrDefaultAsync(s => s.TenantId == tenantId && s.Id == req.StoreId, ct);
        if (store is null) return InventoryOperationResult<InventoryMovementDto>.Fail(InventoryOperationErrorKind.NotFound, "STORE_NOT_FOUND", "Store not found.");
        if (store.Status == InventoryStoreStatus.Archived) return InventoryOperationResult<InventoryMovementDto>.Fail(InventoryOperationErrorKind.Conflict, "STORE_ARCHIVED", "Store is archived.");
        if (!await _siteAccessEvaluator.HasSiteAccessAsync(tenantId, auth.MembershipId!.Value, auth.TenantRole!.Value, store.SiteId, ct))
        {
            return InventoryOperationResult<InventoryMovementDto>.Fail(InventoryOperationErrorKind.Forbidden, "SITE_ACCESS_DENIED", "Site access denied.");
        }

        var part = await _dbContext.SpareParts.AsNoTracking().FirstOrDefaultAsync(p => p.TenantId == tenantId && p.Id == req.PartId, ct);
        if (part is null) return InventoryOperationResult<InventoryMovementDto>.Fail(InventoryOperationErrorKind.NotFound, "PART_NOT_FOUND", "Part not found.");
        if (part.Status == SparePartStatus.Archived) return InventoryOperationResult<InventoryMovementDto>.Fail(InventoryOperationErrorKind.Conflict, "PART_ARCHIVED", "Part is archived.");

        var key = req.IdempotencyKey.Trim();
        var unitCost = req.UnitCostOverride ?? part.UnitCost;
        var now = _timeProvider.GetUtcNow().UtcDateTime;

        var strategy = _dbContext.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(async () =>
        {
            _dbContext.ChangeTracker.Clear();
            await using var tx = await _dbContext.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
            var existing = await _dbContext.InventoryMovements.AsNoTracking()
                .FirstOrDefaultAsync(m => m.TenantId == tenantId && m.StoreId == store.Id && m.IdempotencyKey == key, ct);
            if (existing is not null)
            {
                await tx.RollbackAsync(ct);
                return InventoryOperationResult<InventoryMovementDto>.Success(ToMovementDto(existing, store.Code, part.Sku));
            }

            var balance = await LockOrCreateBalanceAsync(tenantId, store.Id, part.Id, now, ct);
            balance.Receive(req.Quantity, now);

            var movement = InventoryMovement.Create(
                tenantId, store.Id, part.Id, InventoryMovementType.Receipt,
                req.Quantity, unitCost, balance.OnHandQuantity, key, auth.UserId!.Value, now, notes: req.Notes);

            _dbContext.InventoryMovements.Add(movement);
            await _dbContext.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);

            return InventoryOperationResult<InventoryMovementDto>.Success(ToMovementDto(movement, store.Code, part.Sku));
        });
    }

    public async Task<InventoryOperationResult<InventoryMovementDto>> AdjustStockAsync(AdjustStockRequest req, CancellationToken ct = default)
    {
        if (req.QuantityDelta == 0m || string.IsNullOrWhiteSpace(req.IdempotencyKey) || string.IsNullOrWhiteSpace(req.Reason))
        {
            return InventoryOperationResult<InventoryMovementDto>.Fail(InventoryOperationErrorKind.Validation, "INVALID_REQUEST", "Non-zero QuantityDelta, IdempotencyKey, and Reason are required.");
        }

        var auth = await _permissionEvaluator.EvaluateAsync(PermissionCatalog.Tenant.InventoryAdjust, cancellationToken: ct);
        if (!auth.IsAllowed) return FailAuth<InventoryMovementDto>(auth);

        var tenantId = auth.TenantId!.Value;
        var store = await _dbContext.InventoryStores.AsNoTracking().FirstOrDefaultAsync(s => s.TenantId == tenantId && s.Id == req.StoreId, ct);
        if (store is null) return InventoryOperationResult<InventoryMovementDto>.Fail(InventoryOperationErrorKind.NotFound, "STORE_NOT_FOUND", "Store not found.");
        if (!await _siteAccessEvaluator.HasSiteAccessAsync(tenantId, auth.MembershipId!.Value, auth.TenantRole!.Value, store.SiteId, ct))
        {
            return InventoryOperationResult<InventoryMovementDto>.Fail(InventoryOperationErrorKind.Forbidden, "SITE_ACCESS_DENIED", "Site access denied.");
        }

        var part = await _dbContext.SpareParts.AsNoTracking().FirstOrDefaultAsync(p => p.TenantId == tenantId && p.Id == req.PartId, ct);
        if (part is null) return InventoryOperationResult<InventoryMovementDto>.Fail(InventoryOperationErrorKind.NotFound, "PART_NOT_FOUND", "Part not found.");

        var key = req.IdempotencyKey.Trim();
        var now = _timeProvider.GetUtcNow().UtcDateTime;

        var strategy = _dbContext.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(async () =>
        {
            _dbContext.ChangeTracker.Clear();
            await using var tx = await _dbContext.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
            var existing = await _dbContext.InventoryMovements.AsNoTracking()
                .FirstOrDefaultAsync(m => m.TenantId == tenantId && m.StoreId == store.Id && m.IdempotencyKey == key, ct);
            if (existing is not null)
            {
                await tx.RollbackAsync(ct);
                return InventoryOperationResult<InventoryMovementDto>.Success(ToMovementDto(existing, store.Code, part.Sku));
            }

            var balance = await LockOrCreateBalanceAsync(tenantId, store.Id, part.Id, now, ct);
            var qty = Math.Abs(req.QuantityDelta);
            InventoryMovementType moveType;
            try
            {
                if (req.QuantityDelta > 0m)
                {
                    balance.Receive(qty, now);
                    moveType = InventoryMovementType.AdjustmentIncrease;
                }
                else
                {
                    balance.AdjustDecrease(qty, now);
                    moveType = InventoryMovementType.AdjustmentDecrease;
                }
            }
            catch (InvalidOperationException ex)
            {
                await tx.RollbackAsync(ct);
                return InventoryOperationResult<InventoryMovementDto>.Fail(InventoryOperationErrorKind.Conflict, "INSUFFICIENT_STOCK", ex.Message);
            }

            var movement = InventoryMovement.Create(
                tenantId, store.Id, part.Id, moveType, qty, part.UnitCost,
                balance.OnHandQuantity, key, auth.UserId!.Value, now, notes: req.Reason);

            _dbContext.InventoryMovements.Add(movement);
            _dbContext.TenantAuditEvents.Add(TenantAuditEvent.Create(
                tenantId, auth.UserId!.Value, "InventoryAdjusted", "Stock", moveType.ToString(),
                $"Store={store.Code};SKU={part.Sku};Delta={req.QuantityDelta};Reason={req.Reason}", now));
            await _dbContext.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);

            return InventoryOperationResult<InventoryMovementDto>.Success(ToMovementDto(movement, store.Code, part.Sku));
        });
    }

    public async Task<InventoryOperationResult<TransferStockResponse>> TransferStockAsync(TransferStockRequest req, CancellationToken ct = default)
    {
        if (req.SourceStoreId == req.DestinationStoreId || req.Quantity <= 0m || string.IsNullOrWhiteSpace(req.IdempotencyKey))
        {
            return InventoryOperationResult<TransferStockResponse>.Fail(InventoryOperationErrorKind.Validation, "INVALID_TRANSFER", "Distinct stores, positive quantity, and idempotency key are required.");
        }

        var auth = await _permissionEvaluator.EvaluateAsync(PermissionCatalog.Tenant.InventoryManage, cancellationToken: ct);
        if (!auth.IsAllowed) return FailAuth<TransferStockResponse>(auth);

        var tenantId = auth.TenantId!.Value;
        var src = await _dbContext.InventoryStores.AsNoTracking().FirstOrDefaultAsync(s => s.TenantId == tenantId && s.Id == req.SourceStoreId, ct);
        var dst = await _dbContext.InventoryStores.AsNoTracking().FirstOrDefaultAsync(s => s.TenantId == tenantId && s.Id == req.DestinationStoreId, ct);
        if (src is null || dst is null) return InventoryOperationResult<TransferStockResponse>.Fail(InventoryOperationErrorKind.NotFound, "STORE_NOT_FOUND", "Source or destination store not found.");
        if (src.Status == InventoryStoreStatus.Archived || dst.Status == InventoryStoreStatus.Archived)
        {
            return InventoryOperationResult<TransferStockResponse>.Fail(InventoryOperationErrorKind.Conflict, "STORE_ARCHIVED", "Archived stores cannot participate in transfers.");
        }
        if (!await _siteAccessEvaluator.HasSiteAccessAsync(tenantId, auth.MembershipId!.Value, auth.TenantRole!.Value, src.SiteId, ct) ||
            !await _siteAccessEvaluator.HasSiteAccessAsync(tenantId, auth.MembershipId!.Value, auth.TenantRole!.Value, dst.SiteId, ct))
        {
            return InventoryOperationResult<TransferStockResponse>.Fail(InventoryOperationErrorKind.Forbidden, "SITE_ACCESS_DENIED", "Site access denied.");
        }

        var part = await _dbContext.SpareParts.AsNoTracking().FirstOrDefaultAsync(p => p.TenantId == tenantId && p.Id == req.PartId, ct);
        if (part is null) return InventoryOperationResult<TransferStockResponse>.Fail(InventoryOperationErrorKind.NotFound, "PART_NOT_FOUND", "Part not found.");

        var outKey = $"{req.IdempotencyKey.Trim()}:OUT";
        var inKey = $"{req.IdempotencyKey.Trim()}:IN";
        var now = _timeProvider.GetUtcNow().UtcDateTime;

        var strategy = _dbContext.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(async () =>
        {
            _dbContext.ChangeTracker.Clear();
            await using var tx = await _dbContext.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
            var existingOut = await _dbContext.InventoryMovements.AsNoTracking()
                .FirstOrDefaultAsync(m => m.TenantId == tenantId && m.StoreId == src.Id && m.IdempotencyKey == outKey, ct);
            var existingIn = await _dbContext.InventoryMovements.AsNoTracking()
                .FirstOrDefaultAsync(m => m.TenantId == tenantId && m.StoreId == dst.Id && m.IdempotencyKey == inKey, ct);
            if (existingOut is not null && existingIn is not null)
            {
                await tx.RollbackAsync(ct);
                return InventoryOperationResult<TransferStockResponse>.Success(new TransferStockResponse(
                    existingOut.TransferPairId ?? Guid.Empty,
                    ToMovementDto(existingOut, src.Code, part.Sku),
                    ToMovementDto(existingIn, dst.Code, part.Sku)));
            }

            // Lock balances in deterministic StoreId order to prevent deadlocks under opposing transfers
            InventoryStockBalance srcBal, dstBal;
            if (src.Id.CompareTo(dst.Id) < 0)
            {
                srcBal = await LockOrCreateBalanceAsync(tenantId, src.Id, part.Id, now, ct);
                dstBal = await LockOrCreateBalanceAsync(tenantId, dst.Id, part.Id, now, ct);
            }
            else
            {
                dstBal = await LockOrCreateBalanceAsync(tenantId, dst.Id, part.Id, now, ct);
                srcBal = await LockOrCreateBalanceAsync(tenantId, src.Id, part.Id, now, ct);
            }

            try
            {
                srcBal.IssueUnreserved(req.Quantity, now);
                dstBal.Receive(req.Quantity, now);
            }
            catch (InvalidOperationException ex)
            {
                await tx.RollbackAsync(ct);
                return InventoryOperationResult<TransferStockResponse>.Fail(InventoryOperationErrorKind.Conflict, "INSUFFICIENT_STOCK", ex.Message);
            }

            var pairId = Guid.NewGuid();
            var outMove = InventoryMovement.Create(
                tenantId, src.Id, part.Id, InventoryMovementType.TransferOut,
                req.Quantity, part.UnitCost, srcBal.OnHandQuantity, outKey, auth.UserId!.Value, now,
                transferPairId: pairId, notes: req.Notes);
            var inMove = InventoryMovement.Create(
                tenantId, dst.Id, part.Id, InventoryMovementType.TransferIn,
                req.Quantity, part.UnitCost, dstBal.OnHandQuantity, inKey, auth.UserId!.Value, now,
                transferPairId: pairId, notes: req.Notes);

            _dbContext.InventoryMovements.AddRange(outMove, inMove);
            await _dbContext.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);

            return InventoryOperationResult<TransferStockResponse>.Success(new TransferStockResponse(
                pairId,
                ToMovementDto(outMove, src.Code, part.Sku),
                ToMovementDto(inMove, dst.Code, part.Sku)));
        });
    }

    private async Task<InventoryStockBalance> LockOrCreateBalanceAsync(
        Guid tenantId, Guid storeId, Guid partId, DateTime now, CancellationToken ct)
    {
        var locked = await _dbContext.InventoryStockBalances
            .FromSqlInterpolated($"""
                SELECT * FROM platform.inventory_stock_balances
                WHERE tenant_id = {tenantId} AND store_id = {storeId} AND part_id = {partId}
                FOR UPDATE
                """)
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(ct);

        if (locked is not null) return locked;

        // Ensure single creation under race via advisory lock on (storeId, partId)
        var lockKey = BitConverter.ToInt64(storeId.ToByteArray(), 0) ^ BitConverter.ToInt64(partId.ToByteArray(), 0);
        await _dbContext.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock({lockKey})", ct);

        locked = await _dbContext.InventoryStockBalances
            .FromSqlInterpolated($"""
                SELECT * FROM platform.inventory_stock_balances
                WHERE tenant_id = {tenantId} AND store_id = {storeId} AND part_id = {partId}
                FOR UPDATE
                """)
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(ct);

        if (locked is not null) return locked;

        var created = InventoryStockBalance.Create(tenantId, storeId, partId, now);
        _dbContext.InventoryStockBalances.Add(created);
        return created;
    }

    private static SparePartDto ToDto(SparePart p) => new(
        p.Id, p.Sku, p.Name, p.Description, p.UnitOfMeasure, p.UnitCost, p.ReorderPoint, p.Status, p.CreatedAtUtc, p.UpdatedAtUtc, p.Version);

    private static InventoryMovementDto ToMovementDto(InventoryMovement m, string storeCode, string sku) => new(
        m.Id, m.StoreId, storeCode, m.PartId, sku, m.MovementType, m.Quantity, m.UnitCostSnapshot, m.TotalCostSnapshot,
        m.BalanceAfterOnHand, m.IdempotencyKey, m.WorkOrderId, m.TransferPairId, m.Notes, m.ActorUserId, m.CreatedAtUtc);

    private static InventoryOperationResult<T> FailAuth<T>(PermissionEvaluationResult auth) =>
        string.Equals(auth.DenialReason, "Unauthenticated", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(auth.DenialReason, "MissingTenantContext", StringComparison.OrdinalIgnoreCase)
            ? InventoryOperationResult<T>.Fail(InventoryOperationErrorKind.Unauthorized, auth.DenialReason ?? "UNAUTHORIZED", "Authentication is required.")
            : InventoryOperationResult<T>.Fail(InventoryOperationErrorKind.Forbidden, auth.DenialReason ?? "FORBIDDEN", "Permission denied.");
}

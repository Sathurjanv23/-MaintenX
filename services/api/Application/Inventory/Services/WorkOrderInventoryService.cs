namespace MaintenX.Api.Application.Inventory.Services;

using System.Data;
using MaintenX.Api.Application.Authorization.Contracts;
using MaintenX.Api.Application.Authorization.Services;
using MaintenX.Api.Application.Inventory.Contracts;
using MaintenX.Api.Application.WorkOrders.Services;
using MaintenX.Api.Domain.Authorization;
using MaintenX.Api.Domain.Inventory;
using MaintenX.Api.Domain.Tenants;
using MaintenX.Api.Domain.WorkOrders;
using MaintenX.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

public interface IWorkOrderInventoryService
{
    Task<InventoryOperationResult<IReadOnlyList<WorkOrderPartReservationDto>>> ListWorkOrderReservationsAsync(
        Guid workOrderId, CancellationToken ct = default);

    Task<InventoryOperationResult<WorkOrderPartReservationDto>> ReservePartForWorkOrderAsync(
        Guid workOrderId, ReserveWorkOrderPartRequest req, CancellationToken ct = default);

    Task<InventoryOperationResult<WorkOrderPartReservationDto>> ConsumeReservedPartAsync(
        Guid workOrderId, Guid reservationId, ConsumeWorkOrderPartRequest req, CancellationToken ct = default);

    Task<InventoryOperationResult<WorkOrderPartReservationDto>> ReleaseWorkOrderReservationAsync(
        Guid workOrderId, Guid reservationId, CancellationToken ct = default);

    Task ReleaseAllActiveReservationsInCurrentTransactionAsync(
        Guid tenantId, Guid actorUserId, Guid workOrderId, DateTime utcNow, CancellationToken ct = default);
}

public sealed class WorkOrderInventoryService : IWorkOrderInventoryService
{
    private readonly MaintenXDbContext _dbContext;
    private readonly ITenantPermissionEvaluator _permissionEvaluator;
    private readonly ISiteAccessEvaluator _siteAccessEvaluator;
    private readonly TimeProvider _timeProvider;

    public WorkOrderInventoryService(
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

    public async Task<InventoryOperationResult<IReadOnlyList<WorkOrderPartReservationDto>>> ListWorkOrderReservationsAsync(
        Guid workOrderId, CancellationToken ct = default)
    {
        var auth = await _permissionEvaluator.EvaluateAsync(PermissionCatalog.Tenant.WorkOrdersRead, cancellationToken: ct);
        if (!auth.IsAllowed) return FailAuth<IReadOnlyList<WorkOrderPartReservationDto>>(auth);

        var tenantId = auth.TenantId!.Value;
        var wo = await _dbContext.WorkOrders.AsNoTracking()
            .FirstOrDefaultAsync(w => w.TenantId == tenantId && w.Id == workOrderId, ct);
        if (wo is null)
        {
            return InventoryOperationResult<IReadOnlyList<WorkOrderPartReservationDto>>.Fail(
                InventoryOperationErrorKind.NotFound, "WORK_ORDER_NOT_FOUND", "Work order not found.");
        }

        if (!await _siteAccessEvaluator.HasSiteAccessAsync(
                tenantId, auth.MembershipId!.Value, auth.TenantRole!.Value, wo.SiteId, ct))
        {
            return InventoryOperationResult<IReadOnlyList<WorkOrderPartReservationDto>>.Fail(
                InventoryOperationErrorKind.Forbidden, "SITE_ACCESS_DENIED", "You do not have site access for this work order.");
        }

        var rows = await (
            from r in _dbContext.WorkOrderPartReservations.AsNoTracking()
            join s in _dbContext.InventoryStores.AsNoTracking() on r.StoreId equals s.Id
            join p in _dbContext.SpareParts.AsNoTracking() on r.PartId equals p.Id
            where r.TenantId == tenantId && r.WorkOrderId == workOrderId
            orderby r.CreatedAtUtc descending
            select new WorkOrderPartReservationDto(
                r.Id, r.WorkOrderId, r.StoreId, s.Code, r.PartId, p.Sku, p.Name,
                r.ReservedQuantity, r.ConsumedQuantity, r.ReservedQuantity - r.ConsumedQuantity,
                r.UnitCostSnapshot, r.Status, r.CreatedAtUtc, r.UpdatedAtUtc, r.Version)
        ).ToListAsync(ct);

        return InventoryOperationResult<IReadOnlyList<WorkOrderPartReservationDto>>.Success(rows);
    }

    public async Task<InventoryOperationResult<WorkOrderPartReservationDto>> ReservePartForWorkOrderAsync(
        Guid workOrderId, ReserveWorkOrderPartRequest req, CancellationToken ct = default)
    {
        var (allowed, auth, err) = await AuthorizeWorkOrderPartMutationAsync<WorkOrderPartReservationDto>(ct);
        if (!allowed) return err!;

        var tenantId = auth!.TenantId!.Value;
        var now = _timeProvider.GetUtcNow().UtcDateTime;

        var strategy = _dbContext.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(async () =>
        {
            _dbContext.ChangeTracker.Clear();
            await using var tx = await _dbContext.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);

            var wo = await _dbContext.WorkOrders
                .FirstOrDefaultAsync(w => w.TenantId == tenantId && w.Id == workOrderId, ct);
            if (wo is null)
            {
                return InventoryOperationResult<WorkOrderPartReservationDto>.Fail(
                    InventoryOperationErrorKind.NotFound, "WORK_ORDER_NOT_FOUND", "Work order not found.");
            }
            if (wo.Status is WorkOrderStatus.Closed or WorkOrderStatus.Cancelled)
            {
                return InventoryOperationResult<WorkOrderPartReservationDto>.Fail(
                    InventoryOperationErrorKind.Conflict, "WORK_ORDER_NOT_ACTIVE", "Cannot reserve parts for a closed or cancelled work order.");
            }

            if (!await _siteAccessEvaluator.HasSiteAccessAsync(
                    tenantId, auth.MembershipId!.Value, auth.TenantRole!.Value, wo.SiteId, ct))
            {
                return InventoryOperationResult<WorkOrderPartReservationDto>.Fail(
                    InventoryOperationErrorKind.Forbidden, "SITE_ACCESS_DENIED", "You do not have site access for this work order.");
            }

            var store = await _dbContext.InventoryStores.AsNoTracking()
                .FirstOrDefaultAsync(s => s.TenantId == tenantId && s.Id == req.StoreId, ct);
            if (store is null)
            {
                return InventoryOperationResult<WorkOrderPartReservationDto>.Fail(
                    InventoryOperationErrorKind.NotFound, "STORE_NOT_FOUND", "Store not found.");
            }
            if (store.Status != InventoryStoreStatus.Active)
            {
                return InventoryOperationResult<WorkOrderPartReservationDto>.Fail(
                    InventoryOperationErrorKind.Validation, "STORE_ARCHIVED", "Cannot reserve stock from an archived store.");
            }
            if (!await _siteAccessEvaluator.HasSiteAccessAsync(
                    tenantId, auth.MembershipId!.Value, auth.TenantRole!.Value, store.SiteId, ct))
            {
                return InventoryOperationResult<WorkOrderPartReservationDto>.Fail(
                    InventoryOperationErrorKind.Forbidden, "SITE_ACCESS_DENIED", "You do not have site access for this store.");
            }

            var part = await _dbContext.SpareParts.AsNoTracking()
                .FirstOrDefaultAsync(p => p.TenantId == tenantId && p.Id == req.PartId, ct);
            if (part is null)
            {
                return InventoryOperationResult<WorkOrderPartReservationDto>.Fail(
                    InventoryOperationErrorKind.NotFound, "PART_NOT_FOUND", "Spare part not found.");
            }
            if (part.Status != SparePartStatus.Active)
            {
                return InventoryOperationResult<WorkOrderPartReservationDto>.Fail(
                    InventoryOperationErrorKind.Validation, "PART_ARCHIVED", "Cannot reserve an archived spare part.");
            }

            var balance = await LockBalanceAsync(tenantId, store.Id, part.Id, ct);
            if (balance is null)
            {
                return InventoryOperationResult<WorkOrderPartReservationDto>.Fail(
                    InventoryOperationErrorKind.Conflict, "INSUFFICIENT_AVAILABLE_STOCK", "Insufficient available stock to reserve.");
            }

            WorkOrderPartReservation reservation;
            try
            {
                balance.Reserve(req.Quantity, now);
                reservation = WorkOrderPartReservation.Create(
                    tenantId, wo.Id, store.Id, part.Id, req.Quantity, part.UnitCost, auth.UserId!.Value, now);
            }
            catch (InvalidOperationException ex)
            {
                return InventoryOperationResult<WorkOrderPartReservationDto>.Fail(
                    InventoryOperationErrorKind.Conflict, "INSUFFICIENT_AVAILABLE_STOCK", ex.Message);
            }
            catch (Exception ex) when (ex is ArgumentException or ArgumentOutOfRangeException)
            {
                return InventoryOperationResult<WorkOrderPartReservationDto>.Fail(
                    InventoryOperationErrorKind.Validation, "INVALID_RESERVATION", ex.Message);
            }

            _dbContext.WorkOrderPartReservations.Add(reservation);
            _dbContext.TenantAuditEvents.Add(TenantAuditEvent.Create(
                tenantId, auth.UserId!.Value, "WorkOrderPartReserved", "None", reservation.Status.ToString(),
                $"Reserved {reservation.ReservedQuantity} {part.Sku} from {store.Code} for {wo.ReferenceNumber}", now));

            await _dbContext.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);

            return InventoryOperationResult<WorkOrderPartReservationDto>.Success(ToDto(reservation, store.Code, part.Sku, part.Name));
        });
    }

    public async Task<InventoryOperationResult<WorkOrderPartReservationDto>> ConsumeReservedPartAsync(
        Guid workOrderId, Guid reservationId, ConsumeWorkOrderPartRequest req, CancellationToken ct = default)
    {
        var (allowed, auth, err) = await AuthorizeWorkOrderPartMutationAsync<WorkOrderPartReservationDto>(ct);
        if (!allowed) return err!;

        var tenantId = auth!.TenantId!.Value;
        var now = _timeProvider.GetUtcNow().UtcDateTime;

        if (string.IsNullOrWhiteSpace(req.IdempotencyKey))
        {
            return InventoryOperationResult<WorkOrderPartReservationDto>.Fail(
                InventoryOperationErrorKind.Validation, "INVALID_IDEMPOTENCY_KEY", "IdempotencyKey is required.");
        }

        var key = req.IdempotencyKey.Trim();

        var existingMove = await _dbContext.InventoryMovements.AsNoTracking()
            .FirstOrDefaultAsync(m => m.TenantId == tenantId && m.IdempotencyKey == key, ct);
        if (existingMove is not null)
        {
            var existingDto = await LoadReservationDtoAsync(tenantId, workOrderId, reservationId, ct);
            if (existingDto is not null)
            {
                return InventoryOperationResult<WorkOrderPartReservationDto>.Success(existingDto);
            }
        }

        var strategy = _dbContext.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(async () =>
        {
            _dbContext.ChangeTracker.Clear();
            await using var tx = await _dbContext.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);

            var replay = await _dbContext.InventoryMovements.AsNoTracking()
                .FirstOrDefaultAsync(m => m.TenantId == tenantId && m.IdempotencyKey == key, ct);
            if (replay is not null)
            {
                var replayDto = await LoadReservationDtoAsync(tenantId, workOrderId, reservationId, ct);
                if (replayDto is not null)
                {
                    return InventoryOperationResult<WorkOrderPartReservationDto>.Success(replayDto);
                }
            }

            var reservation = await _dbContext.WorkOrderPartReservations
                .FromSqlInterpolated($"""
                    SELECT * FROM platform.work_order_part_reservations
                    WHERE tenant_id = {tenantId} AND work_order_id = {workOrderId} AND id = {reservationId}
                    FOR UPDATE
                    """)
                .IgnoreQueryFilters()
                .FirstOrDefaultAsync(ct);

            if (reservation is null)
            {
                return InventoryOperationResult<WorkOrderPartReservationDto>.Fail(
                    InventoryOperationErrorKind.NotFound, "RESERVATION_NOT_FOUND", "Work order part reservation not found.");
            }

            var wo = await _dbContext.WorkOrders
                .FirstOrDefaultAsync(w => w.TenantId == tenantId && w.Id == workOrderId, ct);
            if (wo is null)
            {
                return InventoryOperationResult<WorkOrderPartReservationDto>.Fail(
                    InventoryOperationErrorKind.NotFound, "WORK_ORDER_NOT_FOUND", "Work order not found.");
            }
            if (wo.Status is WorkOrderStatus.Closed or WorkOrderStatus.Cancelled)
            {
                return InventoryOperationResult<WorkOrderPartReservationDto>.Fail(
                    InventoryOperationErrorKind.Conflict, "WORK_ORDER_NOT_ACTIVE", "Cannot consume parts on a closed or cancelled work order.");
            }
            if (!await _siteAccessEvaluator.HasSiteAccessAsync(
                    tenantId, auth.MembershipId!.Value, auth.TenantRole!.Value, wo.SiteId, ct))
            {
                return InventoryOperationResult<WorkOrderPartReservationDto>.Fail(
                    InventoryOperationErrorKind.Forbidden, "SITE_ACCESS_DENIED", "You do not have site access for this work order.");
            }

            var store = await _dbContext.InventoryStores.AsNoTracking()
                .FirstOrDefaultAsync(s => s.TenantId == tenantId && s.Id == reservation.StoreId, ct);
            var part = await _dbContext.SpareParts.AsNoTracking()
                .FirstOrDefaultAsync(p => p.TenantId == tenantId && p.Id == reservation.PartId, ct);
            if (store is null || part is null)
            {
                return InventoryOperationResult<WorkOrderPartReservationDto>.Fail(
                    InventoryOperationErrorKind.NotFound, "INVENTORY_TARGET_NOT_FOUND", "Store or part not found.");
            }

            var balance = await LockBalanceAsync(tenantId, reservation.StoreId, reservation.PartId, ct);
            if (balance is null)
            {
                return InventoryOperationResult<WorkOrderPartReservationDto>.Fail(
                    InventoryOperationErrorKind.Conflict, "INSUFFICIENT_STOCK_BALANCE", "Stock balance record was not found.");
            }

            InventoryMovement movement;
            var prevReservationStatus = reservation.Status.ToString();
            try
            {
                reservation.Consume(req.Quantity, now);
                balance.ConsumeReserved(req.Quantity, now);
                movement = InventoryMovement.Create(
                    tenantId, store.Id, part.Id, InventoryMovementType.Issue,
                    req.Quantity, reservation.UnitCostSnapshot, balance.OnHandQuantity, key, auth.UserId!.Value, now,
                    workOrderId: wo.Id, notes: req.Notes);
                wo.AddPartsCost(movement.TotalCostSnapshot, now);
            }
            catch (InvalidOperationException ex)
            {
                return InventoryOperationResult<WorkOrderPartReservationDto>.Fail(
                    InventoryOperationErrorKind.Conflict, "CONSUME_RESERVATION_CONFLICT", ex.Message);
            }
            catch (Exception ex) when (ex is ArgumentException or ArgumentOutOfRangeException)
            {
                return InventoryOperationResult<WorkOrderPartReservationDto>.Fail(
                    InventoryOperationErrorKind.Validation, "INVALID_CONSUME_REQUEST", ex.Message);
            }

            _dbContext.InventoryMovements.Add(movement);
            _dbContext.TenantAuditEvents.Add(TenantAuditEvent.Create(
                tenantId, auth.UserId!.Value, "WorkOrderPartConsumed", prevReservationStatus, reservation.Status.ToString(),
                $"Consumed {movement.Quantity} {part.Sku} (cost {movement.TotalCostSnapshot}) on {wo.ReferenceNumber}", now));

            await _dbContext.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);

            return InventoryOperationResult<WorkOrderPartReservationDto>.Success(ToDto(reservation, store.Code, part.Sku, part.Name));
        });
    }

    public async Task<InventoryOperationResult<WorkOrderPartReservationDto>> ReleaseWorkOrderReservationAsync(
        Guid workOrderId, Guid reservationId, CancellationToken ct = default)
    {
        var (allowed, auth, err) = await AuthorizeWorkOrderPartMutationAsync<WorkOrderPartReservationDto>(ct);
        if (!allowed) return err!;

        var tenantId = auth!.TenantId!.Value;
        var now = _timeProvider.GetUtcNow().UtcDateTime;

        var strategy = _dbContext.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(async () =>
        {
            _dbContext.ChangeTracker.Clear();
            await using var tx = await _dbContext.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);

            var reservation = await _dbContext.WorkOrderPartReservations
                .FromSqlInterpolated($"""
                    SELECT * FROM platform.work_order_part_reservations
                    WHERE tenant_id = {tenantId} AND work_order_id = {workOrderId} AND id = {reservationId}
                    FOR UPDATE
                    """)
                .IgnoreQueryFilters()
                .FirstOrDefaultAsync(ct);

            if (reservation is null)
            {
                return InventoryOperationResult<WorkOrderPartReservationDto>.Fail(
                    InventoryOperationErrorKind.NotFound, "RESERVATION_NOT_FOUND", "Work order part reservation not found.");
            }

            var wo = await _dbContext.WorkOrders.AsNoTracking()
                .FirstOrDefaultAsync(w => w.TenantId == tenantId && w.Id == workOrderId, ct);
            if (wo is null)
            {
                return InventoryOperationResult<WorkOrderPartReservationDto>.Fail(
                    InventoryOperationErrorKind.NotFound, "WORK_ORDER_NOT_FOUND", "Work order not found.");
            }
            if (!await _siteAccessEvaluator.HasSiteAccessAsync(
                    tenantId, auth.MembershipId!.Value, auth.TenantRole!.Value, wo.SiteId, ct))
            {
                return InventoryOperationResult<WorkOrderPartReservationDto>.Fail(
                    InventoryOperationErrorKind.Forbidden, "SITE_ACCESS_DENIED", "You do not have site access for this work order.");
            }

            var store = await _dbContext.InventoryStores.AsNoTracking()
                .FirstOrDefaultAsync(s => s.TenantId == tenantId && s.Id == reservation.StoreId, ct);
            var part = await _dbContext.SpareParts.AsNoTracking()
                .FirstOrDefaultAsync(p => p.TenantId == tenantId && p.Id == reservation.PartId, ct);
            if (store is null || part is null)
            {
                return InventoryOperationResult<WorkOrderPartReservationDto>.Fail(
                    InventoryOperationErrorKind.NotFound, "INVENTORY_TARGET_NOT_FOUND", "Store or part not found.");
            }

            var balance = await LockBalanceAsync(tenantId, reservation.StoreId, reservation.PartId, ct);
            var prevReservationStatus = reservation.Status.ToString();
            var released = reservation.ReleaseRemaining(now);
            if (released > 0m && balance is not null)
            {
                balance.ReleaseReservation(released, now);
            }

            _dbContext.TenantAuditEvents.Add(TenantAuditEvent.Create(
                tenantId, auth.UserId!.Value, "WorkOrderPartReservationReleased", prevReservationStatus, reservation.Status.ToString(),
                $"Released {released} {part.Sku} reservation on {wo.ReferenceNumber}", now));

            await _dbContext.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);

            return InventoryOperationResult<WorkOrderPartReservationDto>.Success(ToDto(reservation, store.Code, part.Sku, part.Name));
        });
    }

    public async Task ReleaseAllActiveReservationsInCurrentTransactionAsync(
        Guid tenantId, Guid actorUserId, Guid workOrderId, DateTime utcNow, CancellationToken ct = default)
    {
        var activeReservations = await _dbContext.WorkOrderPartReservations
            .FromSqlInterpolated($"""
                SELECT * FROM platform.work_order_part_reservations
                WHERE tenant_id = {tenantId}
                  AND work_order_id = {workOrderId}
                  AND status IN ({WorkOrderPartReservationStatus.Active.ToString()}, {WorkOrderPartReservationStatus.PartiallyConsumed.ToString()})
                ORDER BY store_id, part_id, id
                FOR UPDATE
                """)
            .IgnoreQueryFilters()
            .ToListAsync(ct);

        if (activeReservations.Count == 0) return;

        var balanceByKey = new Dictionary<(Guid StoreId, Guid PartId), InventoryStockBalance>();
        foreach (var pair in activeReservations.Select(r => (r.StoreId, r.PartId)).Distinct().OrderBy(x => x.StoreId).ThenBy(x => x.PartId))
        {
            var bal = await LockBalanceAsync(tenantId, pair.StoreId, pair.PartId, ct);
            if (bal is not null)
            {
                balanceByKey[pair] = bal;
            }
        }

        foreach (var r in activeReservations)
        {
            var prevReservationStatus = r.Status.ToString();
            var released = r.ReleaseRemaining(utcNow);
            if (released > 0m && balanceByKey.TryGetValue((r.StoreId, r.PartId), out var bal))
            {
                bal.ReleaseReservation(released, utcNow);
            }

            _dbContext.TenantAuditEvents.Add(TenantAuditEvent.Create(
                tenantId, actorUserId, "WorkOrderPartReservationReleased", prevReservationStatus, r.Status.ToString(),
                $"Auto-released {released} reserved units for cancelled work order {workOrderId}", utcNow));
        }
    }

    private async Task<(bool Allowed, PermissionEvaluationResult? Auth, InventoryOperationResult<T>? Error)>
        AuthorizeWorkOrderPartMutationAsync<T>(CancellationToken ct)
    {
        var manageAuth = await _permissionEvaluator.EvaluateAsync(PermissionCatalog.Tenant.InventoryManage, cancellationToken: ct);
        if (manageAuth.IsAllowed)
        {
            return (true, manageAuth, null);
        }

        var completeAuth = await _permissionEvaluator.EvaluateAsync(PermissionCatalog.Tenant.WorkOrdersComplete, cancellationToken: ct);
        if (completeAuth.IsAllowed)
        {
            return (true, completeAuth, null);
        }

        return (false, null, FailAuth<T>(completeAuth));
    }

    private async Task<InventoryStockBalance?> LockBalanceAsync(Guid tenantId, Guid storeId, Guid partId, CancellationToken ct) =>
        await _dbContext.InventoryStockBalances
            .FromSqlInterpolated($"""
                SELECT * FROM platform.inventory_stock_balances
                WHERE tenant_id = {tenantId} AND store_id = {storeId} AND part_id = {partId}
                FOR UPDATE
                """)
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(ct);

    private async Task<WorkOrderPartReservationDto?> LoadReservationDtoAsync(
        Guid tenantId, Guid workOrderId, Guid reservationId, CancellationToken ct) =>
        await (
            from r in _dbContext.WorkOrderPartReservations.AsNoTracking()
            join s in _dbContext.InventoryStores.AsNoTracking() on r.StoreId equals s.Id
            join p in _dbContext.SpareParts.AsNoTracking() on r.PartId equals p.Id
            where r.TenantId == tenantId && r.WorkOrderId == workOrderId && r.Id == reservationId
            select new WorkOrderPartReservationDto(
                r.Id, r.WorkOrderId, r.StoreId, s.Code, r.PartId, p.Sku, p.Name,
                r.ReservedQuantity, r.ConsumedQuantity, r.ReservedQuantity - r.ConsumedQuantity,
                r.UnitCostSnapshot, r.Status, r.CreatedAtUtc, r.UpdatedAtUtc, r.Version)
        ).FirstOrDefaultAsync(ct);

    private static WorkOrderPartReservationDto ToDto(WorkOrderPartReservation r, string storeCode, string sku, string partName) => new(
        r.Id, r.WorkOrderId, r.StoreId, storeCode, r.PartId, sku, partName,
        r.ReservedQuantity, r.ConsumedQuantity, r.RemainingQuantity,
        r.UnitCostSnapshot, r.Status, r.CreatedAtUtc, r.UpdatedAtUtc, r.Version);

    private static InventoryOperationResult<T> FailAuth<T>(PermissionEvaluationResult auth) =>
        string.Equals(auth.DenialReason, "Unauthenticated", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(auth.DenialReason, "MissingTenantContext", StringComparison.OrdinalIgnoreCase)
            ? InventoryOperationResult<T>.Fail(InventoryOperationErrorKind.Unauthorized, auth.DenialReason ?? "UNAUTHORIZED", "Authentication is required.")
            : InventoryOperationResult<T>.Fail(InventoryOperationErrorKind.Forbidden, auth.DenialReason ?? "FORBIDDEN", "Permission denied.");
}

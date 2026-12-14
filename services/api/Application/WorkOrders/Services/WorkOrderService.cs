namespace MaintenX.Api.Application.WorkOrders.Services;

using System.Data;
using MaintenX.Api.Application.Authorization.Services;
using MaintenX.Api.Application.Facilities.Contracts;
using MaintenX.Api.Application.Inventory.Services;
using MaintenX.Api.Application.Notifications.Contracts;
using MaintenX.Api.Application.Notifications.Services;
using MaintenX.Api.Application.WorkOrders.Contracts;
using MaintenX.Api.Domain.Assets;
using MaintenX.Api.Domain.Auth;
using MaintenX.Api.Domain.Authorization;
using MaintenX.Api.Domain.Facilities;
using MaintenX.Api.Domain.Tenants;
using MaintenX.Api.Domain.WorkOrders;
using MaintenX.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

public sealed class WorkOrderService : IWorkOrderService
{
    private readonly MaintenXDbContext _dbContext;
    private readonly ITenantPermissionEvaluator _permissionEvaluator;
    private readonly ISiteAccessEvaluator _siteAccessEvaluator;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<WorkOrderService> _logger;
    private readonly INotificationOutboxWriter? _outboxWriter;
    private readonly IWorkOrderInventoryService? _workOrderInventoryService;

    public WorkOrderService(
        MaintenXDbContext dbContext,
        ITenantPermissionEvaluator permissionEvaluator,
        ISiteAccessEvaluator siteAccessEvaluator,
        TimeProvider timeProvider,
        ILogger<WorkOrderService> logger,
        INotificationOutboxWriter? outboxWriter = null,
        IWorkOrderInventoryService? workOrderInventoryService = null)
    {
        _dbContext = dbContext ?? throw new ArgumentNullException(nameof(dbContext));
        _permissionEvaluator = permissionEvaluator ?? throw new ArgumentNullException(nameof(permissionEvaluator));
        _siteAccessEvaluator = siteAccessEvaluator ?? throw new ArgumentNullException(nameof(siteAccessEvaluator));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _outboxWriter = outboxWriter;
        _workOrderInventoryService = workOrderInventoryService;
    }

    private sealed record AuthContext(Guid TenantId, Guid UserId, Guid MembershipId, TenantMembershipRole Role);

    private async Task<(bool Allowed, AuthContext? Context, WorkOrderOperationResult<T>? Error)> AuthorizeAsync<T>(
        PermissionKey permission,
        CancellationToken ct)
    {
        var eval = await _permissionEvaluator.EvaluateAsync(permission, cancellationToken: ct);
        if (!eval.IsAllowed || !eval.TenantId.HasValue || !eval.UserId.HasValue || !eval.MembershipId.HasValue || !eval.TenantRole.HasValue)
        {
            return (false, null, WorkOrderOperationResult<T>.Forbidden(
                eval.DenialReason ?? "You do not have permission to perform this work-order operation."));
        }

        return (true, new AuthContext(eval.TenantId.Value, eval.UserId.Value, eval.MembershipId.Value, eval.TenantRole.Value), null);
    }

    private async Task AcquireTenantLockAsync(Guid tenantId, CancellationToken ct)
    {
        var lockKey = BitConverter.ToInt64(tenantId.ToByteArray(), 0) ^ 0x5A4B3C2D1E0FL;
        await _dbContext.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock({lockKey});", ct);
    }

    private async Task<WorkOrderOperationResult<T>> ExecuteMutationAsync<T>(
        Guid tenantId,
        Func<Task<WorkOrderOperationResult<T>>> action,
        CancellationToken ct)
    {
        if (_dbContext.Database.CurrentTransaction is not null)
        {
            try
            {
                await AcquireTenantLockAsync(tenantId, ct);
                return await action();
            }
            catch (DbUpdateConcurrencyException)
            {
                return WorkOrderOperationResult<T>.Conflict("Work order was modified concurrently.", "CONCURRENCY_CONFLICT");
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
            {
                return WorkOrderOperationResult<T>.Validation(ex.Message);
            }
            catch (DbUpdateException ex)
            {
                _logger.LogWarning(ex, "Database constraint violation during work order mutation for Tenant {TenantId}.", tenantId);
                return WorkOrderOperationResult<T>.Conflict("Work order constraint conflict.", "CONSTRAINT_CONFLICT");
            }
        }

        var strategy = _dbContext.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(async () =>
        {
            await using var tx = await _dbContext.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
            try
            {
                await AcquireTenantLockAsync(tenantId, ct);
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
                return WorkOrderOperationResult<T>.Conflict("Work order was modified concurrently.", "CONCURRENCY_CONFLICT");
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
            {
                await tx.RollbackAsync(ct);
                return WorkOrderOperationResult<T>.Validation(ex.Message);
            }
            catch (DbUpdateException ex)
            {
                await tx.RollbackAsync(ct);
                _logger.LogWarning(ex, "Database constraint violation during work order mutation for tenant {TenantId}", tenantId);
                return WorkOrderOperationResult<T>.Conflict("Operation violated a database uniqueness or referential constraint.", "CONSTRAINT_CONFLICT");
            }
        });
    }

    private static (int Page, int PageSize) NormalizePaging(int page, int pageSize) =>
        (page < 1 ? 1 : page, pageSize < 1 ? 25 : Math.Min(pageSize, 100));

    public async Task<WorkOrderOperationResult<PagedResult<WorkOrderResponse>>> ListWorkOrdersAsync(
        WorkOrderQueryParameters query,
        CancellationToken ct = default)
    {
        var (allowed, ctx, err) = await AuthorizeAsync<PagedResult<WorkOrderResponse>>(PermissionCatalog.Tenant.WorkOrdersRead, ct);
        if (!allowed) return err!;

        var authorizedSites = await _siteAccessEvaluator.GetAuthorizedSiteIdsAsync(ctx!.TenantId, ctx.MembershipId, ctx.Role, ct);
        var (page, pageSize) = NormalizePaging(query.Page, query.PageSize);

        var q = _dbContext.WorkOrders.AsNoTracking().Where(w => w.TenantId == ctx.TenantId);
        if (authorizedSites is not null)
        {
            if (authorizedSites.Count == 0)
            {
                return WorkOrderOperationResult<PagedResult<WorkOrderResponse>>.Ok(
                    new PagedResult<WorkOrderResponse>(Array.Empty<WorkOrderResponse>(), page, pageSize, 0));
            }
            q = q.Where(w => authorizedSites.Contains(w.SiteId));
        }

        if (query.Status.HasValue) q = q.Where(w => w.Status == query.Status.Value);
        if (query.Priority.HasValue) q = q.Where(w => w.Priority == query.Priority.Value);
        if (query.Category.HasValue) q = q.Where(w => w.Category == query.Category.Value);
        if (query.SiteId.HasValue) q = q.Where(w => w.SiteId == query.SiteId.Value);
        if (query.AssetId.HasValue) q = q.Where(w => w.AssetId == query.AssetId.Value);
        if (query.AssignedToUserId.HasValue) q = q.Where(w => w.AssignedToUserId == query.AssignedToUserId.Value);
        if (query.RequesterUserId.HasValue) q = q.Where(w => w.RequesterUserId == query.RequesterUserId.Value);

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var term = query.Search.Trim().ToLowerInvariant();
            q = q.Where(w => w.Title.ToLower().Contains(term) || w.ReferenceNumber.ToLower().Contains(term));
        }

        q = (query.SortBy?.ToLowerInvariant(), query.SortDescending) switch
        {
            ("priority", true) => q.OrderByDescending(w => w.Priority).ThenByDescending(w => w.ReportedAtUtc),
            ("priority", false) => q.OrderBy(w => w.Priority).ThenByDescending(w => w.ReportedAtUtc),
            ("reference", true) => q.OrderByDescending(w => w.ReferenceNumber),
            ("reference", false) => q.OrderBy(w => w.ReferenceNumber),
            (_, false) => q.OrderBy(w => w.ReportedAtUtc).ThenBy(w => w.Id),
            _ => q.OrderByDescending(w => w.ReportedAtUtc).ThenBy(w => w.Id)
        };

        var total = await q.CountAsync(ct);
        var items = await q.Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct);
        var mapped = await MapWorkOrdersAsync(ctx.TenantId, items, ct);
        return WorkOrderOperationResult<PagedResult<WorkOrderResponse>>.Ok(new PagedResult<WorkOrderResponse>(mapped, page, pageSize, total));
    }

    public async Task<WorkOrderOperationResult<WorkOrderResponse>> GetWorkOrderAsync(Guid workOrderId, CancellationToken ct = default)
    {
        var (allowed, ctx, err) = await AuthorizeAsync<WorkOrderResponse>(PermissionCatalog.Tenant.WorkOrdersRead, ct);
        if (!allowed) return err!;

        var wo = await _dbContext.WorkOrders.AsNoTracking()
            .FirstOrDefaultAsync(w => w.TenantId == ctx!.TenantId && w.Id == workOrderId, ct);
        if (wo is null) return WorkOrderOperationResult<WorkOrderResponse>.NotFound("Work order was not found.");

        if (!await _siteAccessEvaluator.HasSiteAccessAsync(ctx!.TenantId, ctx.MembershipId, ctx.Role, wo.SiteId, ct))
        {
            return WorkOrderOperationResult<WorkOrderResponse>.Forbidden("You do not have site access for this work order.", "SITE_ACCESS_DENIED");
        }

        var mapped = await MapWorkOrdersAsync(ctx.TenantId, new[] { wo }, ct);
        return WorkOrderOperationResult<WorkOrderResponse>.Ok(mapped[0]);
    }

    public async Task<WorkOrderOperationResult<WorkOrderResponse>> CreateWorkOrderAsync(
        CreateWorkOrderRequest request,
        string? correlationId = null,
        CancellationToken ct = default)
    {
        var (allowed, ctx, err) = await AuthorizeAsync<WorkOrderResponse>(PermissionCatalog.Tenant.WorkOrdersCreate, ct);
        if (!allowed) return err!;

        if (!await _siteAccessEvaluator.HasSiteAccessAsync(ctx!.TenantId, ctx.MembershipId, ctx.Role, request.SiteId, ct))
        {
            return WorkOrderOperationResult<WorkOrderResponse>.Forbidden("You do not have site access to create work orders at this site.", "SITE_ACCESS_DENIED");
        }

        return await ExecuteMutationAsync(ctx.TenantId, async () =>
        {
            if (!string.IsNullOrWhiteSpace(request.IdempotencyKey))
            {
                var normKey = request.IdempotencyKey.Trim();
                var existing = await _dbContext.WorkOrders.AsNoTracking()
                    .FirstOrDefaultAsync(w => w.TenantId == ctx.TenantId && w.IdempotencyKey == normKey, ct);
                if (existing is not null)
                {
                    var replay = await MapWorkOrdersAsync(ctx.TenantId, new[] { existing }, ct);
                    return WorkOrderOperationResult<WorkOrderResponse>.Ok(replay[0]);
                }
            }

            var locErr = await ValidateActiveLocationAsync<WorkOrderResponse>(
                ctx.TenantId, request.SiteId, request.BuildingId, request.FloorId, request.FacilityUnitId, ct);
            if (locErr is not null) return locErr;

            if (request.AssetId.HasValue)
            {
                var asset = await _dbContext.Assets.AsNoTracking()
                    .FirstOrDefaultAsync(a => a.TenantId == ctx.TenantId && a.Id == request.AssetId.Value, ct);
                if (asset is null) return WorkOrderOperationResult<WorkOrderResponse>.NotFound("Asset was not found.", "ASSET_NOT_FOUND");
                if (asset.Status is AssetStatus.Archived or AssetStatus.Retired)
                    return WorkOrderOperationResult<WorkOrderResponse>.Conflict("Cannot create a work order for an archived or retired asset.", "ASSET_INELIGIBLE");
                if (asset.SiteId != request.SiteId)
                    return WorkOrderOperationResult<WorkOrderResponse>.Validation("Asset does not belong to the specified site.");
            }

            var count = await _dbContext.WorkOrders.AsNoTracking().CountAsync(w => w.TenantId == ctx.TenantId, ct);
            var refNum = $"WO-{(count + 1):D6}";
            var now = _timeProvider.GetUtcNow().UtcDateTime;

            var wo = WorkOrder.Create(
                ctx.TenantId, refNum, request.Title, request.Description,
                request.Category, request.Priority, ctx.UserId,
                request.SiteId, request.BuildingId, request.FloorId, request.FacilityUnitId, request.AssetId,
                request.ScheduledStartAtUtc, request.ScheduledDueAtUtc, request.IdempotencyKey, now);

            _dbContext.WorkOrders.Add(wo);
            _dbContext.WorkOrderHistories.Add(WorkOrderHistory.Record(
                ctx.TenantId, wo.Id, ctx.UserId, WorkOrderAction.Created,
                null, wo.Status, null, null, "Work order reported", now, wo.Version, correlationId));
            _dbContext.TenantAuditEvents.Add(TenantAuditEvent.Create(
                ctx.TenantId, ctx.UserId, "WorkOrderCreated", "None", wo.Status.ToString(),
                $"Created work order {wo.ReferenceNumber} ({wo.Id})", now));

            await _dbContext.SaveChangesAsync(ct);
            var mapped = await MapWorkOrdersAsync(ctx.TenantId, new[] { wo }, ct);
            return WorkOrderOperationResult<WorkOrderResponse>.Ok(mapped[0]);
        }, ct);
    }

    public async Task<WorkOrderOperationResult<WorkOrderResponse>> CreateFromMaintenanceScheduleAsync(
        CreatePreventiveWorkOrderCommand command,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (command.TenantId == Guid.Empty) return WorkOrderOperationResult<WorkOrderResponse>.Validation("TenantId is required.");
        if (command.ScheduleId == Guid.Empty || command.OccurrenceId == Guid.Empty)
            return WorkOrderOperationResult<WorkOrderResponse>.Validation("ScheduleId and OccurrenceId are required.");
        if (command.SystemActorUserId != MaintenX.Api.Application.MaintenanceSchedules.Services.MaintenanceSystemActors.PreventiveMaintenanceWorkerId)
            return WorkOrderOperationResult<WorkOrderResponse>.Forbidden(
                "Only the trusted preventive maintenance system actor may generate scheduled work orders.",
                "INVALID_SYSTEM_ACTOR");

        return await ExecuteMutationAsync(command.TenantId, async () =>
        {
            var existingByOcc = await _dbContext.WorkOrders.AsNoTracking()
                .FirstOrDefaultAsync(w => w.TenantId == command.TenantId &&
                                          (w.MaintenanceScheduleOccurrenceId == command.OccurrenceId ||
                                           w.IdempotencyKey == command.IdempotencyKey), ct);
            if (existingByOcc is not null)
            {
                var replay = await MapWorkOrdersAsync(command.TenantId, new[] { existingByOcc }, ct);
                return WorkOrderOperationResult<WorkOrderResponse>.Ok(replay[0]);
            }

            var locErr = await ValidateActiveLocationAsync<WorkOrderResponse>(
                command.TenantId, command.SiteId, command.BuildingId, command.FloorId, command.FacilityUnitId, ct);
            if (locErr is not null) return locErr;

            if (command.AssetId.HasValue)
            {
                var asset = await _dbContext.Assets.AsNoTracking()
                    .FirstOrDefaultAsync(a => a.TenantId == command.TenantId && a.Id == command.AssetId.Value, ct);
                if (asset is null) return WorkOrderOperationResult<WorkOrderResponse>.NotFound("Asset was not found.", "ASSET_NOT_FOUND");
                if (asset.Status is AssetStatus.Archived or AssetStatus.Retired)
                    return WorkOrderOperationResult<WorkOrderResponse>.Conflict("Cannot generate a work order for an archived or retired asset.", "ASSET_INELIGIBLE");
                if (asset.SiteId != command.SiteId)
                    return WorkOrderOperationResult<WorkOrderResponse>.Validation("Asset does not belong to the specified site.");
            }

            var count = await _dbContext.WorkOrders.AsNoTracking().CountAsync(w => w.TenantId == command.TenantId, ct);
            var refNum = $"WO-{(count + 1):D6}";
            var now = _timeProvider.GetUtcNow().UtcDateTime;

            var wo = WorkOrder.Create(
                command.TenantId, refNum, command.Title, command.Description,
                command.Category, command.Priority, command.SystemActorUserId,
                command.SiteId, command.BuildingId, command.FloorId, command.FacilityUnitId, command.AssetId,
                command.ScheduledStartAtUtc, command.ScheduledDueAtUtc, command.IdempotencyKey, now);

            wo.AttachPreventiveMaintenanceContext(
                command.ScheduleId, command.OccurrenceId, command.AssignedTeamId,
                command.SafetyGuidelines, command.ChecklistSnapshotJson);

            _dbContext.WorkOrders.Add(wo);
            _dbContext.WorkOrderHistories.Add(WorkOrderHistory.Record(
                command.TenantId, wo.Id, command.SystemActorUserId, WorkOrderAction.Created,
                null, wo.Status, null, null, $"Auto-generated from PM schedule {command.ScheduleId}", now, wo.Version, command.CorrelationId));

            if (command.AssignedToUserId.HasValue)
            {
                var prevStatus = wo.Status;
                wo.Assign(command.AssignedToUserId.Value, now);
                _dbContext.WorkOrderHistories.Add(WorkOrderHistory.Record(
                    command.TenantId, wo.Id, command.SystemActorUserId, WorkOrderAction.Assigned,
                    prevStatus, wo.Status, null, command.AssignedToUserId.Value,
                    "Default PM assignee applied", now, wo.Version, command.CorrelationId));
            }

            _dbContext.TenantAuditEvents.Add(TenantAuditEvent.Create(
                command.TenantId, command.SystemActorUserId, "PreventiveWorkOrderGenerated", "None", wo.Status.ToString(),
                $"Generated work order {wo.ReferenceNumber} ({wo.Id}) for PM schedule {command.ScheduleId} occurrence {command.OccurrenceId}", now));

            _outboxWriter?.EnqueueWorkOrderEvent(
                command.TenantId,
                NotificationEventTypes.PreventiveWorkOrderGenerated,
                $"pm:{command.ScheduleId}:occ:{command.OccurrenceId}",
                wo.SiteId,
                wo.Id,
                wo.ReferenceNumber,
                wo.Title,
                wo.Priority.ToString(),
                wo.Status.ToString(),
                wo.AssignedToUserId,
                command.SystemActorUserId,
                command.CorrelationId,
                now);

            await _dbContext.SaveChangesAsync(ct);
            var mapped = await MapWorkOrdersAsync(command.TenantId, new[] { wo }, ct);
            return WorkOrderOperationResult<WorkOrderResponse>.Ok(mapped[0]);
        }, ct);
    }

    public async Task<WorkOrderOperationResult<WorkOrderResponse>> UpdateWorkOrderAsync(
        Guid workOrderId,
        UpdateWorkOrderRequest request,
        string? correlationId = null,
        CancellationToken ct = default)
    {
        var (allowed, ctx, err) = await AuthorizeAsync<WorkOrderResponse>(PermissionCatalog.Tenant.WorkOrdersManage, ct);
        if (!allowed) return err!;

        return await ExecuteMutationAsync(ctx!.TenantId, async () =>
        {
            var wo = await _dbContext.WorkOrders.FirstOrDefaultAsync(w => w.TenantId == ctx.TenantId && w.Id == workOrderId, ct);
            if (wo is null) return WorkOrderOperationResult<WorkOrderResponse>.NotFound("Work order was not found.");
            if (wo.Version != request.ExpectedVersion)
                return WorkOrderOperationResult<WorkOrderResponse>.Conflict("Work order was modified concurrently.", "CONCURRENCY_CONFLICT");

            var now = _timeProvider.GetUtcNow().UtcDateTime;
            if (!wo.UpdateMetadata(request.Title, request.Description, request.Category, request.ScheduledStartAtUtc, request.ScheduledDueAtUtc, now))
            {
                var unchanged = await MapWorkOrdersAsync(ctx.TenantId, new[] { wo }, ct);
                return WorkOrderOperationResult<WorkOrderResponse>.Ok(unchanged[0]);
            }

            _dbContext.WorkOrderHistories.Add(WorkOrderHistory.Record(
                ctx.TenantId, wo.Id, ctx.UserId, WorkOrderAction.MetadataUpdated,
                wo.Status, wo.Status, wo.AssignedToUserId, wo.AssignedToUserId, "Metadata updated", now, wo.Version, correlationId));
            _dbContext.TenantAuditEvents.Add(TenantAuditEvent.Create(
                ctx.TenantId, ctx.UserId, "WorkOrderUpdated", wo.Status.ToString(), wo.Status.ToString(),
                $"Updated work order {wo.ReferenceNumber} v{wo.Version}", now));

            await _dbContext.SaveChangesAsync(ct);
            var mapped = await MapWorkOrdersAsync(ctx.TenantId, new[] { wo }, ct);
            return WorkOrderOperationResult<WorkOrderResponse>.Ok(mapped[0]);
        }, ct);
    }

    public async Task<WorkOrderOperationResult<WorkOrderResponse>> TriageWorkOrderAsync(
        Guid workOrderId,
        TriageWorkOrderRequest request,
        string? correlationId = null,
        CancellationToken ct = default)
    {
        var (allowed, ctx, err) = await AuthorizeAsync<WorkOrderResponse>(PermissionCatalog.Tenant.WorkOrdersManage, ct);
        if (!allowed) return err!;

        return await ExecuteMutationAsync(ctx!.TenantId, async () =>
        {
            var wo = await _dbContext.WorkOrders.FirstOrDefaultAsync(w => w.TenantId == ctx.TenantId && w.Id == workOrderId, ct);
            if (wo is null) return WorkOrderOperationResult<WorkOrderResponse>.NotFound("Work order was not found.");
            if (wo.Version != request.ExpectedVersion)
                return WorkOrderOperationResult<WorkOrderResponse>.Conflict("Work order was modified concurrently.", "CONCURRENCY_CONFLICT");

            var prevStatus = wo.Status;
            var now = _timeProvider.GetUtcNow().UtcDateTime;
            if (!wo.Triage(request.Priority, request.ScheduledDueAtUtc, now))
            {
                var unchanged = await MapWorkOrdersAsync(ctx.TenantId, new[] { wo }, ct);
                return WorkOrderOperationResult<WorkOrderResponse>.Ok(unchanged[0]);
            }

            _dbContext.WorkOrderHistories.Add(WorkOrderHistory.Record(
                ctx.TenantId, wo.Id, ctx.UserId, WorkOrderAction.Triaged,
                prevStatus, wo.Status, wo.AssignedToUserId, wo.AssignedToUserId, $"Triaged priority {wo.Priority}", now, wo.Version, correlationId));
            _dbContext.TenantAuditEvents.Add(TenantAuditEvent.Create(
                ctx.TenantId, ctx.UserId, "WorkOrderTriaged", prevStatus.ToString(), wo.Status.ToString(),
                $"Triaged work order {wo.ReferenceNumber} priority={wo.Priority} v{wo.Version}", now));

            await _dbContext.SaveChangesAsync(ct);
            var mapped = await MapWorkOrdersAsync(ctx.TenantId, new[] { wo }, ct);
            return WorkOrderOperationResult<WorkOrderResponse>.Ok(mapped[0]);
        }, ct);
    }

    public async Task<WorkOrderOperationResult<WorkOrderResponse>> AssignWorkOrderAsync(
        Guid workOrderId,
        AssignWorkOrderRequest request,
        string? correlationId = null,
        CancellationToken ct = default)
    {
        var (allowed, ctx, err) = await AuthorizeAsync<WorkOrderResponse>(PermissionCatalog.Tenant.WorkOrdersAssign, ct);
        if (!allowed) return err!;

        return await ExecuteMutationAsync(ctx!.TenantId, async () =>
        {
            var wo = await _dbContext.WorkOrders.FirstOrDefaultAsync(w => w.TenantId == ctx.TenantId && w.Id == workOrderId, ct);
            if (wo is null) return WorkOrderOperationResult<WorkOrderResponse>.NotFound("Work order was not found.");
            if (wo.Version != request.ExpectedVersion)
                return WorkOrderOperationResult<WorkOrderResponse>.Conflict("Work order was modified concurrently.", "CONCURRENCY_CONFLICT");

            var membership = await _dbContext.TenantMemberships.AsNoTracking()
                .FirstOrDefaultAsync(m => m.TenantId == ctx.TenantId && m.UserId == request.AssigneeUserId && m.Status == TenantMembershipStatus.Active, ct);
            if (membership is null)
                return WorkOrderOperationResult<WorkOrderResponse>.NotFound("Active assignee membership was not found in this tenant.", "ASSIGNEE_NOT_FOUND");

            var userActive = await _dbContext.Users.AsNoTracking()
                .AnyAsync(u => u.Id == request.AssigneeUserId && u.Status == UserStatus.Active, ct);
            if (!userActive)
                return WorkOrderOperationResult<WorkOrderResponse>.Conflict("Assignee user account is not active.", "ASSIGNEE_INACTIVE");

            if (!TenantRolePermissionMap.HasPermission(membership.Role, PermissionCatalog.Tenant.WorkOrdersComplete))
                return WorkOrderOperationResult<WorkOrderResponse>.Forbidden("Assignee role lacks work-order completion permission.", "ASSIGNEE_UNAUTHORIZED");

            if (!await _siteAccessEvaluator.HasSiteAccessAsync(ctx.TenantId, membership.Id, membership.Role, wo.SiteId, ct))
                return WorkOrderOperationResult<WorkOrderResponse>.Forbidden("Assignee does not have site access for this work order.", "ASSIGNEE_SITE_ACCESS_DENIED");

            var prevStatus = wo.Status;
            var prevAssignee = wo.AssignedToUserId;
            var now = _timeProvider.GetUtcNow().UtcDateTime;
            if (!wo.Assign(request.AssigneeUserId, now))
            {
                var unchanged = await MapWorkOrdersAsync(ctx.TenantId, new[] { wo }, ct);
                return WorkOrderOperationResult<WorkOrderResponse>.Ok(unchanged[0]);
            }

            var action = prevAssignee.HasValue ? WorkOrderAction.Reassigned : WorkOrderAction.Assigned;
            _dbContext.WorkOrderHistories.Add(WorkOrderHistory.Record(
                ctx.TenantId, wo.Id, ctx.UserId, action,
                prevStatus, wo.Status, prevAssignee, wo.AssignedToUserId, request.Reason, now, wo.Version, correlationId));
            _dbContext.TenantAuditEvents.Add(TenantAuditEvent.Create(
                ctx.TenantId, ctx.UserId, action.ToString(), prevStatus.ToString(), wo.Status.ToString(),
                $"{action} work order {wo.ReferenceNumber} to {wo.AssignedToUserId} v{wo.Version}", now));

            var notifEventType = prevAssignee.HasValue
                ? NotificationEventTypes.WorkOrderReassigned
                : NotificationEventTypes.WorkOrderAssigned;
            _outboxWriter?.EnqueueWorkOrderEvent(
                ctx.TenantId,
                notifEventType,
                $"wo:{wo.Id}:{notifEventType}:v{wo.Version}",
                wo.SiteId,
                wo.Id,
                wo.ReferenceNumber,
                wo.Title,
                wo.Priority.ToString(),
                wo.Status.ToString(),
                wo.AssignedToUserId,
                ctx.UserId,
                correlationId,
                now);

            await _dbContext.SaveChangesAsync(ct);
            var mapped = await MapWorkOrdersAsync(ctx.TenantId, new[] { wo }, ct);
            return WorkOrderOperationResult<WorkOrderResponse>.Ok(mapped[0]);
        }, ct);
    }

    public async Task<WorkOrderOperationResult<WorkOrderResponse>> StartWorkAsync(
        Guid workOrderId,
        WorkOrderActionVersionRequest request,
        string? correlationId = null,
        CancellationToken ct = default)
    {
        var (allowed, ctx, err) = await AuthorizeAsync<WorkOrderResponse>(PermissionCatalog.Tenant.WorkOrdersComplete, ct);
        if (!allowed) return err!;

        return await ExecuteMutationAsync(ctx!.TenantId, async () =>
        {
            var wo = await _dbContext.WorkOrders.FirstOrDefaultAsync(w => w.TenantId == ctx.TenantId && w.Id == workOrderId, ct);
            if (wo is null) return WorkOrderOperationResult<WorkOrderResponse>.NotFound("Work order was not found.");
            if (wo.Version != request.ExpectedVersion)
                return WorkOrderOperationResult<WorkOrderResponse>.Conflict("Work order was modified concurrently.", "CONCURRENCY_CONFLICT");

            if (!await _siteAccessEvaluator.HasSiteAccessAsync(ctx.TenantId, ctx.MembershipId, ctx.Role, wo.SiteId, ct))
                return WorkOrderOperationResult<WorkOrderResponse>.Forbidden("You do not have site access for this work order.", "SITE_ACCESS_DENIED");

            var isManager = TenantRolePermissionMap.HasPermission(ctx.Role, PermissionCatalog.Tenant.WorkOrdersManage);
            if (!isManager && wo.AssignedToUserId != ctx.UserId)
                return WorkOrderOperationResult<WorkOrderResponse>.Forbidden("Only the assigned technician or a manager can execute this work order.", "NOT_ASSIGNED_TECHNICIAN");

            if (!string.IsNullOrWhiteSpace(wo.SafetyGuidelines))
            {
                var currentHash = WorkOrderSafetyAcknowledgement.ComputeSafetySnapshotHash(wo.SafetyGuidelines);
                var acknowledged = await _dbContext.WorkOrderSafetyAcknowledgements.AsNoTracking()
                    .AnyAsync(a => a.TenantId == ctx.TenantId &&
                                   a.WorkOrderId == wo.Id &&
                                   a.TechnicianUserId == ctx.UserId &&
                                   a.SafetySnapshotHash == currentHash &&
                                   a.IsConfirmed, ct);
                if (!acknowledged)
                {
                    return WorkOrderOperationResult<WorkOrderResponse>.Validation(
                        "Safety guidelines must be acknowledged before starting work.",
                        "SAFETY_ACKNOWLEDGEMENT_REQUIRED");
                }
            }

            var prevStatus = wo.Status;
            var now = _timeProvider.GetUtcNow().UtcDateTime;
            wo.StartWork(ctx.UserId, now);

            _dbContext.WorkOrderHistories.Add(WorkOrderHistory.Record(
                ctx.TenantId, wo.Id, ctx.UserId, WorkOrderAction.Started,
                prevStatus, wo.Status, wo.AssignedToUserId, wo.AssignedToUserId, null, now, wo.Version, correlationId));
            _dbContext.TenantAuditEvents.Add(TenantAuditEvent.Create(
                ctx.TenantId, ctx.UserId, "WorkStarted", prevStatus.ToString(), wo.Status.ToString(),
                $"WorkStarted on {wo.ReferenceNumber} v{wo.Version}", now));

            await _dbContext.SaveChangesAsync(ct);
            var mapped = await MapWorkOrdersAsync(ctx.TenantId, new[] { wo }, ct);
            return WorkOrderOperationResult<WorkOrderResponse>.Ok(mapped[0]);
        }, ct);
    }

    public Task<WorkOrderOperationResult<WorkOrderResponse>> PutOnHoldAsync(
        Guid workOrderId,
        WorkOrderReasonRequest request,
        string? correlationId = null,
        CancellationToken ct = default) =>
        ExecuteTechnicianActionAsync(workOrderId, request.ExpectedVersion, WorkOrderAction.Held, "WorkOrderHeld",
            (wo, _, now) => { wo.PutOnHold(request.Reason, now); return request.Reason; }, correlationId, ct, requireManage: true);

    public Task<WorkOrderOperationResult<WorkOrderResponse>> ResumeWorkAsync(
        Guid workOrderId,
        WorkOrderActionVersionRequest request,
        string? correlationId = null,
        CancellationToken ct = default) =>
        ExecuteTechnicianActionAsync(workOrderId, request.ExpectedVersion, WorkOrderAction.Resumed, "WorkOrderResumed",
            (wo, _, now) => { wo.ResumeWork(now); return null; }, correlationId, ct);

    public async Task<WorkOrderOperationResult<WorkOrderResponse>> SubmitResolutionAsync(
        Guid workOrderId,
        SubmitWorkOrderResolutionRequest request,
        string? correlationId = null,
        CancellationToken ct = default)
    {
        var (allowed, ctx, err) = await AuthorizeAsync<WorkOrderResponse>(PermissionCatalog.Tenant.WorkOrdersComplete, ct);
        if (!allowed) return err!;

        return await ExecuteMutationAsync(ctx!.TenantId, async () =>
        {
            var wo = await _dbContext.WorkOrders.FirstOrDefaultAsync(w => w.TenantId == ctx.TenantId && w.Id == workOrderId, ct);
            if (wo is null) return WorkOrderOperationResult<WorkOrderResponse>.NotFound("Work order was not found.");
            if (wo.Version != request.ExpectedVersion)
                return WorkOrderOperationResult<WorkOrderResponse>.Conflict("Work order was modified concurrently.", "CONCURRENCY_CONFLICT");

            if (!await _siteAccessEvaluator.HasSiteAccessAsync(ctx.TenantId, ctx.MembershipId, ctx.Role, wo.SiteId, ct))
                return WorkOrderOperationResult<WorkOrderResponse>.Forbidden("You do not have site access for this work order.", "SITE_ACCESS_DENIED");

            var isManager = TenantRolePermissionMap.HasPermission(ctx.Role, PermissionCatalog.Tenant.WorkOrdersManage);
            if (!isManager && wo.AssignedToUserId != ctx.UserId)
                return WorkOrderOperationResult<WorkOrderResponse>.Forbidden("Only the assigned technician or a manager can execute this work order.", "NOT_ASSIGNED_TECHNICIAN");

            if (!string.IsNullOrWhiteSpace(wo.SafetyGuidelines))
            {
                var currentHash = WorkOrderSafetyAcknowledgement.ComputeSafetySnapshotHash(wo.SafetyGuidelines);
                var acknowledged = await _dbContext.WorkOrderSafetyAcknowledgements.AsNoTracking()
                    .AnyAsync(a => a.TenantId == ctx.TenantId &&
                                   a.WorkOrderId == wo.Id &&
                                   a.TechnicianUserId == ctx.UserId &&
                                   a.SafetySnapshotHash == currentHash &&
                                   a.IsConfirmed, ct);
                if (!acknowledged)
                {
                    return WorkOrderOperationResult<WorkOrderResponse>.Validation(
                        "Safety guidelines must be acknowledged before submitting work order resolution.",
                        "SAFETY_ACKNOWLEDGEMENT_REQUIRED");
                }
            }

            var snapshot = WorkOrderChecklistSnapshotParser.Parse(wo.ChecklistSnapshotJson);
            if (snapshot is not null)
            {
                var requiredKeys = snapshot.Items.Where(i => i.IsRequired).Select(i => i.ItemKey).ToList();
                if (requiredKeys.Count > 0)
                {
                    var completedKeys = await _dbContext.WorkOrderChecklistExecutions
                        .AsNoTracking()
                        .Where(e => e.TenantId == ctx.TenantId && e.WorkOrderId == wo.Id && e.IsCompleted)
                        .Select(e => e.ChecklistItemKey)
                        .ToListAsync(ct);

                    var completedSet = new HashSet<string>(completedKeys, StringComparer.Ordinal);
                    if (requiredKeys.Any(k => !completedSet.Contains(k)))
                    {
                        return WorkOrderOperationResult<WorkOrderResponse>.Validation(
                            "All required checklist items must be completed before submitting resolution.",
                            "REQUIRED_CHECKLIST_INCOMPLETE");
                    }
                }
            }

            var prevStatus = wo.Status;
            var now = _timeProvider.GetUtcNow().UtcDateTime;
            wo.SubmitResolution(request.ResolutionSummary, request.LaborMinutes, request.LaborCost, request.PartsCost, now);

            _dbContext.WorkOrderHistories.Add(WorkOrderHistory.Record(
                ctx.TenantId, wo.Id, ctx.UserId, WorkOrderAction.ResolutionSubmitted,
                prevStatus, wo.Status, wo.AssignedToUserId, wo.AssignedToUserId, request.ResolutionSummary, now, wo.Version, correlationId));
            _dbContext.TenantAuditEvents.Add(TenantAuditEvent.Create(
                ctx.TenantId, ctx.UserId, "WorkOrderResolutionSubmitted", prevStatus.ToString(), wo.Status.ToString(),
                $"WorkOrderResolutionSubmitted on {wo.ReferenceNumber} v{wo.Version}", now));

            await _dbContext.SaveChangesAsync(ct);
            var mapped = await MapWorkOrdersAsync(ctx.TenantId, new[] { wo }, ct);
            return WorkOrderOperationResult<WorkOrderResponse>.Ok(mapped[0]);
        }, ct);
    }

    public async Task<WorkOrderOperationResult<WorkOrderChecklistResponse>> GetWorkOrderChecklistAsync(
        Guid workOrderId,
        CancellationToken ct = default)
    {
        var (allowed, ctx, err) = await AuthorizeAsync<WorkOrderChecklistResponse>(PermissionCatalog.Tenant.WorkOrdersRead, ct);
        if (!allowed) return err!;

        var wo = await _dbContext.WorkOrders.AsNoTracking()
            .FirstOrDefaultAsync(w => w.TenantId == ctx!.TenantId && w.Id == workOrderId, ct);
        if (wo is null) return WorkOrderOperationResult<WorkOrderChecklistResponse>.NotFound("Work order was not found.");

        if (!await _siteAccessEvaluator.HasSiteAccessAsync(ctx!.TenantId, ctx.MembershipId, ctx.Role, wo.SiteId, ct))
            return WorkOrderOperationResult<WorkOrderChecklistResponse>.Forbidden("You do not have site access for this work order.", "SITE_ACCESS_DENIED");

        var snapshot = WorkOrderChecklistSnapshotParser.Parse(wo.ChecklistSnapshotJson);
        if (snapshot is null)
        {
            return WorkOrderOperationResult<WorkOrderChecklistResponse>.Ok(
                new WorkOrderChecklistResponse(wo.Id, null, null, 0, wo.SafetyGuidelines, false, true, Array.Empty<WorkOrderChecklistItemStateResponse>()));
        }

        var executions = await _dbContext.WorkOrderChecklistExecutions.AsNoTracking()
            .Where(e => e.TenantId == ctx.TenantId && e.WorkOrderId == wo.Id)
            .ToDictionaryAsync(e => e.ChecklistItemKey, StringComparer.Ordinal, ct);

        var items = snapshot.Items
            .OrderBy(i => i.SortOrder)
            .Select(i =>
            {
                executions.TryGetValue(i.ItemKey, out var exec);
                return new WorkOrderChecklistItemStateResponse(
                    i.ItemKey,
                    i.SortOrder,
                    i.Title,
                    i.Instructions,
                    i.IsRequired,
                    exec?.IsCompleted ?? false,
                    exec?.ResponseValue,
                    exec?.CompletedByUserId,
                    exec?.CompletedAtUtc,
                    exec?.Version);
            })
            .ToArray();

        var allRequiredCompleted = items.Where(i => i.IsRequired).All(i => i.IsCompleted);

        return WorkOrderOperationResult<WorkOrderChecklistResponse>.Ok(new WorkOrderChecklistResponse(
            wo.Id,
            snapshot.ChecklistId,
            snapshot.ChecklistName,
            snapshot.SnapshotVersion,
            snapshot.SafetyGuidelines ?? wo.SafetyGuidelines,
            true,
            allRequiredCompleted,
            items));
    }

    public async Task<WorkOrderOperationResult<WorkOrderChecklistItemStateResponse>> UpsertWorkOrderChecklistItemAsync(
        Guid workOrderId,
        UpdateWorkOrderChecklistItemRequest request,
        string? correlationId = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (string.IsNullOrWhiteSpace(request.ChecklistItemKey))
            return WorkOrderOperationResult<WorkOrderChecklistItemStateResponse>.Validation("ChecklistItemKey is required.");

        var (allowed, ctx, err) = await AuthorizeAsync<WorkOrderChecklistItemStateResponse>(PermissionCatalog.Tenant.WorkOrdersComplete, ct);
        if (!allowed) return err!;

        return await ExecuteMutationAsync(ctx!.TenantId, async () =>
        {
            var wo = await _dbContext.WorkOrders.AsNoTracking()
                .FirstOrDefaultAsync(w => w.TenantId == ctx.TenantId && w.Id == workOrderId, ct);
            if (wo is null) return WorkOrderOperationResult<WorkOrderChecklistItemStateResponse>.NotFound("Work order was not found.");

            if (!await _siteAccessEvaluator.HasSiteAccessAsync(ctx.TenantId, ctx.MembershipId, ctx.Role, wo.SiteId, ct))
                return WorkOrderOperationResult<WorkOrderChecklistItemStateResponse>.Forbidden("You do not have site access for this work order.", "SITE_ACCESS_DENIED");

            var isManager = TenantRolePermissionMap.HasPermission(ctx.Role, PermissionCatalog.Tenant.WorkOrdersManage);
            if (!isManager && wo.AssignedToUserId != ctx.UserId)
                return WorkOrderOperationResult<WorkOrderChecklistItemStateResponse>.Forbidden("Only the assigned technician or a manager can execute this work order.", "NOT_ASSIGNED_TECHNICIAN");

            if (wo.Status is WorkOrderStatus.Closed or WorkOrderStatus.Cancelled or WorkOrderStatus.PendingVerification)
                return WorkOrderOperationResult<WorkOrderChecklistItemStateResponse>.Conflict("Checklist items cannot be modified in the current work order status.", "INVALID_LIFECYCLE_STATE");

            var snapshot = WorkOrderChecklistSnapshotParser.Parse(wo.ChecklistSnapshotJson);
            if (snapshot is null)
                return WorkOrderOperationResult<WorkOrderChecklistItemStateResponse>.Validation("This work order does not have a checklist snapshot.", "NO_CHECKLIST_SNAPSHOT");

            var normalizedKey = request.ChecklistItemKey.Trim();
            var snapshotItem = snapshot.Items.FirstOrDefault(i => string.Equals(i.ItemKey, normalizedKey, StringComparison.Ordinal));
            if (snapshotItem is null)
                return WorkOrderOperationResult<WorkOrderChecklistItemStateResponse>.Validation("Checklist item was not found in this work order's snapshot.", "UNKNOWN_CHECKLIST_ITEM");

            var now = _timeProvider.GetUtcNow().UtcDateTime;
            var existing = await _dbContext.WorkOrderChecklistExecutions
                .FirstOrDefaultAsync(e => e.TenantId == ctx.TenantId && e.WorkOrderId == wo.Id && e.ChecklistItemKey == normalizedKey, ct);

            if (existing is null)
            {
                if (request.ExpectedVersion.HasValue && request.ExpectedVersion.Value != 0)
                    return WorkOrderOperationResult<WorkOrderChecklistItemStateResponse>.Conflict("Checklist item was modified concurrently.", "CONCURRENCY_CONFLICT");

                existing = WorkOrderChecklistExecution.Create(
                    ctx.TenantId,
                    wo.Id,
                    snapshotItem.ItemKey,
                    snapshot.SnapshotVersion,
                    snapshotItem.IsRequired,
                    request.IsCompleted,
                    request.ResponseValue,
                    ctx.UserId,
                    now);
                _dbContext.WorkOrderChecklistExecutions.Add(existing);
            }
            else
            {
                if (request.ExpectedVersion.HasValue && existing.Version != request.ExpectedVersion.Value)
                    return WorkOrderOperationResult<WorkOrderChecklistItemStateResponse>.Conflict("Checklist item was modified concurrently.", "CONCURRENCY_CONFLICT");

                existing.UpdateExecution(request.IsCompleted, request.ResponseValue, ctx.UserId, now);
            }

            _dbContext.TenantAuditEvents.Add(TenantAuditEvent.Create(
                ctx.TenantId, ctx.UserId, "WorkOrderChecklistItemUpdated",
                wo.Status.ToString(), wo.Status.ToString(),
                $"Updated checklist item {snapshotItem.ItemKey} (completed={existing.IsCompleted}) on {wo.ReferenceNumber}", now));

            await _dbContext.SaveChangesAsync(ct);

            return WorkOrderOperationResult<WorkOrderChecklistItemStateResponse>.Ok(new WorkOrderChecklistItemStateResponse(
                snapshotItem.ItemKey,
                snapshotItem.SortOrder,
                snapshotItem.Title,
                snapshotItem.Instructions,
                snapshotItem.IsRequired,
                existing.IsCompleted,
                existing.ResponseValue,
                existing.CompletedByUserId,
                existing.CompletedAtUtc,
                existing.Version));
        }, ct);
    }

    public async Task<WorkOrderOperationResult<WorkOrderSafetyStatusResponse>> GetWorkOrderSafetyStatusAsync(
        Guid workOrderId,
        CancellationToken ct = default)
    {
        var (allowed, ctx, err) = await AuthorizeAsync<WorkOrderSafetyStatusResponse>(PermissionCatalog.Tenant.WorkOrdersRead, ct);
        if (!allowed) return err!;

        var wo = await _dbContext.WorkOrders.AsNoTracking()
            .FirstOrDefaultAsync(w => w.TenantId == ctx!.TenantId && w.Id == workOrderId, ct);
        if (wo is null) return WorkOrderOperationResult<WorkOrderSafetyStatusResponse>.NotFound("Work order was not found.");

        if (!await _siteAccessEvaluator.HasSiteAccessAsync(ctx!.TenantId, ctx.MembershipId, ctx.Role, wo.SiteId, ct))
            return WorkOrderOperationResult<WorkOrderSafetyStatusResponse>.Forbidden("You do not have site access for this work order.", "SITE_ACCESS_DENIED");

        var requires = !string.IsNullOrWhiteSpace(wo.SafetyGuidelines);
        var hash = requires ? WorkOrderSafetyAcknowledgement.ComputeSafetySnapshotHash(wo.SafetyGuidelines) : null;

        var acks = await _dbContext.WorkOrderSafetyAcknowledgements.AsNoTracking()
            .Where(a => a.TenantId == ctx.TenantId && a.WorkOrderId == wo.Id)
            .OrderByDescending(a => a.AcknowledgedAtUtc)
            .Select(a => new WorkOrderSafetyAcknowledgementResponse(
                a.Id, a.WorkOrderId, a.TechnicianUserId, a.SafetySnapshotHash, a.IsConfirmed, a.AcknowledgedAtUtc))
            .ToListAsync(ct);

        var currentAck = requires && acks.Any(a => a.TechnicianUserId == ctx.UserId && a.SafetySnapshotHash == hash && a.IsConfirmed);

        return WorkOrderOperationResult<WorkOrderSafetyStatusResponse>.Ok(
            new WorkOrderSafetyStatusResponse(wo.Id, requires, wo.SafetyGuidelines, hash, currentAck, acks));
    }

    public async Task<WorkOrderOperationResult<WorkOrderSafetyAcknowledgementResponse>> AcknowledgeSafetyAsync(
        Guid workOrderId,
        AcknowledgeWorkOrderSafetyRequest request,
        string? correlationId = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!request.IsConfirmed)
            return WorkOrderOperationResult<WorkOrderSafetyAcknowledgementResponse>.Validation("Safety acknowledgement confirmation must be true.", "CONFIRMATION_REQUIRED");

        var (allowed, ctx, err) = await AuthorizeAsync<WorkOrderSafetyAcknowledgementResponse>(PermissionCatalog.Tenant.WorkOrdersComplete, ct);
        if (!allowed) return err!;

        return await ExecuteMutationAsync(ctx!.TenantId, async () =>
        {
            var wo = await _dbContext.WorkOrders.AsNoTracking()
                .FirstOrDefaultAsync(w => w.TenantId == ctx.TenantId && w.Id == workOrderId, ct);
            if (wo is null) return WorkOrderOperationResult<WorkOrderSafetyAcknowledgementResponse>.NotFound("Work order was not found.");

            if (!await _siteAccessEvaluator.HasSiteAccessAsync(ctx.TenantId, ctx.MembershipId, ctx.Role, wo.SiteId, ct))
                return WorkOrderOperationResult<WorkOrderSafetyAcknowledgementResponse>.Forbidden("You do not have site access for this work order.", "SITE_ACCESS_DENIED");

            var isManager = TenantRolePermissionMap.HasPermission(ctx.Role, PermissionCatalog.Tenant.WorkOrdersManage);
            if (!isManager && wo.AssignedToUserId != ctx.UserId)
                return WorkOrderOperationResult<WorkOrderSafetyAcknowledgementResponse>.Forbidden("Only the assigned technician or a manager can acknowledge safety instructions.", "NOT_ASSIGNED_TECHNICIAN");

            if (wo.Status is WorkOrderStatus.Closed or WorkOrderStatus.Cancelled or WorkOrderStatus.PendingVerification)
                return WorkOrderOperationResult<WorkOrderSafetyAcknowledgementResponse>.Conflict("Safety instructions cannot be acknowledged in the current work order status.", "INVALID_LIFECYCLE_STATE");

            if (string.IsNullOrWhiteSpace(wo.SafetyGuidelines))
                return WorkOrderOperationResult<WorkOrderSafetyAcknowledgementResponse>.Validation("This work order does not have safety guidelines.", "NO_SAFETY_GUIDELINES");

            var currentHash = WorkOrderSafetyAcknowledgement.ComputeSafetySnapshotHash(wo.SafetyGuidelines);
            if (!string.IsNullOrWhiteSpace(request.ExpectedSafetyHash) &&
                !string.Equals(request.ExpectedSafetyHash.Trim(), currentHash, StringComparison.OrdinalIgnoreCase))
            {
                return WorkOrderOperationResult<WorkOrderSafetyAcknowledgementResponse>.Conflict(
                    "Safety guidelines snapshot hash does not match the current work order instructions.",
                    "STALE_SAFETY_SNAPSHOT");
            }

            var existing = await _dbContext.WorkOrderSafetyAcknowledgements.AsNoTracking()
                .FirstOrDefaultAsync(a => a.TenantId == ctx.TenantId &&
                                          a.WorkOrderId == wo.Id &&
                                          a.TechnicianUserId == ctx.UserId &&
                                          a.SafetySnapshotHash == currentHash, ct);
            if (existing is not null)
            {
                return WorkOrderOperationResult<WorkOrderSafetyAcknowledgementResponse>.Ok(
                    new WorkOrderSafetyAcknowledgementResponse(
                        existing.Id, existing.WorkOrderId, existing.TechnicianUserId,
                        existing.SafetySnapshotHash, existing.IsConfirmed, existing.AcknowledgedAtUtc));
            }

            var now = _timeProvider.GetUtcNow().UtcDateTime;
            var ack = WorkOrderSafetyAcknowledgement.Create(ctx.TenantId, wo.Id, ctx.UserId, wo.SafetyGuidelines, now);
            _dbContext.WorkOrderSafetyAcknowledgements.Add(ack);

            _dbContext.TenantAuditEvents.Add(TenantAuditEvent.Create(
                ctx.TenantId, ctx.UserId, "WorkOrderSafetyAcknowledged",
                wo.Status.ToString(), wo.Status.ToString(),
                $"Safety guidelines acknowledged (hash {currentHash[..12]}...) on {wo.ReferenceNumber}", now));

            await _dbContext.SaveChangesAsync(ct);

            return WorkOrderOperationResult<WorkOrderSafetyAcknowledgementResponse>.Ok(
                new WorkOrderSafetyAcknowledgementResponse(
                    ack.Id, ack.WorkOrderId, ack.TechnicianUserId,
                    ack.SafetySnapshotHash, ack.IsConfirmed, ack.AcknowledgedAtUtc));
        }, ct);
    }

    public async Task<WorkOrderOperationResult<WorkOrderResponse>> VerifyAndCloseAsync(
        Guid workOrderId,
        VerifyWorkOrderRequest request,
        string? correlationId = null,
        CancellationToken ct = default)
    {
        var (allowed, ctx, err) = await AuthorizeAsync<WorkOrderResponse>(PermissionCatalog.Tenant.WorkOrdersVerify, ct);
        if (!allowed) return err!;

        return await ExecuteMutationAsync(ctx!.TenantId, async () =>
        {
            var wo = await _dbContext.WorkOrders.FirstOrDefaultAsync(w => w.TenantId == ctx.TenantId && w.Id == workOrderId, ct);
            if (wo is null) return WorkOrderOperationResult<WorkOrderResponse>.NotFound("Work order was not found.");
            if (wo.Version != request.ExpectedVersion)
                return WorkOrderOperationResult<WorkOrderResponse>.Conflict("Work order was modified concurrently.", "CONCURRENCY_CONFLICT");

            var prevStatus = wo.Status;
            var now = _timeProvider.GetUtcNow().UtcDateTime;
            wo.VerifyAndClose(ctx.UserId, request.VerificationNotes, now);

            _dbContext.WorkOrderHistories.Add(WorkOrderHistory.Record(
                ctx.TenantId, wo.Id, ctx.UserId, WorkOrderAction.VerifiedAndClosed,
                prevStatus, wo.Status, wo.AssignedToUserId, wo.AssignedToUserId, request.VerificationNotes, now, wo.Version, correlationId));
            _dbContext.TenantAuditEvents.Add(TenantAuditEvent.Create(
                ctx.TenantId, ctx.UserId, "WorkOrderVerifiedAndClosed", prevStatus.ToString(), wo.Status.ToString(),
                $"Verified and closed work order {wo.ReferenceNumber} v{wo.Version}", now));

            await _dbContext.SaveChangesAsync(ct);
            var mapped = await MapWorkOrdersAsync(ctx.TenantId, new[] { wo }, ct);
            return WorkOrderOperationResult<WorkOrderResponse>.Ok(mapped[0]);
        }, ct);
    }

    public async Task<WorkOrderOperationResult<WorkOrderResponse>> ReopenWorkOrderAsync(
        Guid workOrderId,
        WorkOrderReasonRequest request,
        string? correlationId = null,
        CancellationToken ct = default)
    {
        var (allowed, ctx, err) = await AuthorizeAsync<WorkOrderResponse>(PermissionCatalog.Tenant.WorkOrdersManage, ct);
        if (!allowed) return err!;

        return await ExecuteMutationAsync(ctx!.TenantId, async () =>
        {
            var wo = await _dbContext.WorkOrders.FirstOrDefaultAsync(w => w.TenantId == ctx.TenantId && w.Id == workOrderId, ct);
            if (wo is null) return WorkOrderOperationResult<WorkOrderResponse>.NotFound("Work order was not found.");
            if (wo.Version != request.ExpectedVersion)
                return WorkOrderOperationResult<WorkOrderResponse>.Conflict("Work order was modified concurrently.", "CONCURRENCY_CONFLICT");

            var prevStatus = wo.Status;
            var now = _timeProvider.GetUtcNow().UtcDateTime;
            wo.Reopen(request.Reason, now);

            _dbContext.WorkOrderHistories.Add(WorkOrderHistory.Record(
                ctx.TenantId, wo.Id, ctx.UserId, WorkOrderAction.Reopened,
                prevStatus, wo.Status, wo.AssignedToUserId, wo.AssignedToUserId, request.Reason, now, wo.Version, correlationId));
            _dbContext.TenantAuditEvents.Add(TenantAuditEvent.Create(
                ctx.TenantId, ctx.UserId, "WorkOrderReopened", prevStatus.ToString(), wo.Status.ToString(),
                $"Reopened work order {wo.ReferenceNumber} v{wo.Version}", now));

            _outboxWriter?.EnqueueWorkOrderEvent(
                ctx.TenantId,
                NotificationEventTypes.WorkOrderReopened,
                $"wo:{wo.Id}:reopen:v{wo.Version}",
                wo.SiteId,
                wo.Id,
                wo.ReferenceNumber,
                wo.Title,
                wo.Priority.ToString(),
                wo.Status.ToString(),
                wo.AssignedToUserId,
                ctx.UserId,
                correlationId,
                now);

            await _dbContext.SaveChangesAsync(ct);
            var mapped = await MapWorkOrdersAsync(ctx.TenantId, new[] { wo }, ct);
            return WorkOrderOperationResult<WorkOrderResponse>.Ok(mapped[0]);
        }, ct);
    }

    public async Task<WorkOrderOperationResult<WorkOrderResponse>> CancelWorkOrderAsync(
        Guid workOrderId,
        WorkOrderReasonRequest request,
        string? correlationId = null,
        CancellationToken ct = default)
    {
        var (allowed, ctx, err) = await AuthorizeAsync<WorkOrderResponse>(PermissionCatalog.Tenant.WorkOrdersManage, ct);
        if (!allowed) return err!;

        return await ExecuteMutationAsync(ctx!.TenantId, async () =>
        {
            var wo = await _dbContext.WorkOrders.FirstOrDefaultAsync(w => w.TenantId == ctx.TenantId && w.Id == workOrderId, ct);
            if (wo is null) return WorkOrderOperationResult<WorkOrderResponse>.NotFound("Work order was not found.");
            if (wo.Version != request.ExpectedVersion)
                return WorkOrderOperationResult<WorkOrderResponse>.Conflict("Work order was modified concurrently.", "CONCURRENCY_CONFLICT");

            var prevStatus = wo.Status;
            var now = _timeProvider.GetUtcNow().UtcDateTime;
            wo.Cancel(request.Reason, now);

            if (_workOrderInventoryService is not null)
            {
                await _workOrderInventoryService.ReleaseAllActiveReservationsInCurrentTransactionAsync(
                    ctx.TenantId, ctx.UserId, wo.Id, now, ct);
            }

            _dbContext.WorkOrderHistories.Add(WorkOrderHistory.Record(
                ctx.TenantId, wo.Id, ctx.UserId, WorkOrderAction.Cancelled,
                prevStatus, wo.Status, wo.AssignedToUserId, wo.AssignedToUserId, request.Reason, now, wo.Version, correlationId));
            _dbContext.TenantAuditEvents.Add(TenantAuditEvent.Create(
                ctx.TenantId, ctx.UserId, "WorkOrderCancelled", prevStatus.ToString(), wo.Status.ToString(),
                $"Cancelled work order {wo.ReferenceNumber} v{wo.Version}", now));

            _outboxWriter?.EnqueueWorkOrderEvent(
                ctx.TenantId,
                NotificationEventTypes.WorkOrderCancelled,
                $"wo:{wo.Id}:cancel:v{wo.Version}",
                wo.SiteId,
                wo.Id,
                wo.ReferenceNumber,
                wo.Title,
                wo.Priority.ToString(),
                wo.Status.ToString(),
                wo.AssignedToUserId,
                ctx.UserId,
                correlationId,
                now);

            await _dbContext.SaveChangesAsync(ct);
            var mapped = await MapWorkOrdersAsync(ctx.TenantId, new[] { wo }, ct);
            return WorkOrderOperationResult<WorkOrderResponse>.Ok(mapped[0]);
        }, ct);
    }

    public async Task<WorkOrderOperationResult<PagedResult<WorkOrderHistoryResponse>>> ListWorkOrderHistoryAsync(
        Guid workOrderId,
        int page = 1,
        int pageSize = 25,
        CancellationToken ct = default)
    {
        var (allowed, ctx, err) = await AuthorizeAsync<PagedResult<WorkOrderHistoryResponse>>(PermissionCatalog.Tenant.WorkOrdersRead, ct);
        if (!allowed) return err!;

        var wo = await _dbContext.WorkOrders.AsNoTracking()
            .FirstOrDefaultAsync(w => w.TenantId == ctx!.TenantId && w.Id == workOrderId, ct);
        if (wo is null) return WorkOrderOperationResult<PagedResult<WorkOrderHistoryResponse>>.NotFound("Work order was not found.");

        if (!await _siteAccessEvaluator.HasSiteAccessAsync(ctx!.TenantId, ctx.MembershipId, ctx.Role, wo.SiteId, ct))
        {
            return WorkOrderOperationResult<PagedResult<WorkOrderHistoryResponse>>.Forbidden("You do not have site access for this work order.", "SITE_ACCESS_DENIED");
        }

        var (normPage, normSize) = NormalizePaging(page, pageSize);
        var q = _dbContext.WorkOrderHistories.AsNoTracking()
            .Where(h => h.TenantId == ctx.TenantId && h.WorkOrderId == workOrderId)
            .OrderByDescending(h => h.OccurredAtUtc)
            .ThenByDescending(h => h.ResultingVersion);

        var total = await q.CountAsync(ct);
        var items = await q.Skip((normPage - 1) * normSize).Take(normSize)
            .Select(h => new WorkOrderHistoryResponse(
                h.Id, h.TenantId, h.WorkOrderId, h.ActorUserId, h.Action.ToString(),
                h.PreviousStatus.HasValue ? h.PreviousStatus.Value.ToString() : null,
                h.ResultingStatus.ToString(),
                h.PreviousAssigneeUserId, h.ResultingAssigneeUserId,
                h.Reason, h.OccurredAtUtc, h.ResultingVersion, h.CorrelationId))
            .ToListAsync(ct);

        return WorkOrderOperationResult<PagedResult<WorkOrderHistoryResponse>>.Ok(
            new PagedResult<WorkOrderHistoryResponse>(items, normPage, normSize, total));
    }

    private async Task<WorkOrderOperationResult<WorkOrderResponse>> ExecuteTechnicianActionAsync(
        Guid workOrderId,
        long expectedVersion,
        WorkOrderAction action,
        string auditAction,
        Func<WorkOrder, Guid, DateTime, string?> mutate,
        string? correlationId,
        CancellationToken ct,
        bool requireManage = false)
    {
        var perm = requireManage ? PermissionCatalog.Tenant.WorkOrdersManage : PermissionCatalog.Tenant.WorkOrdersComplete;
        var (allowed, ctx, err) = await AuthorizeAsync<WorkOrderResponse>(perm, ct);
        if (!allowed) return err!;

        return await ExecuteMutationAsync(ctx!.TenantId, async () =>
        {
            var wo = await _dbContext.WorkOrders.FirstOrDefaultAsync(w => w.TenantId == ctx.TenantId && w.Id == workOrderId, ct);
            if (wo is null) return WorkOrderOperationResult<WorkOrderResponse>.NotFound("Work order was not found.");
            if (wo.Version != expectedVersion)
                return WorkOrderOperationResult<WorkOrderResponse>.Conflict("Work order was modified concurrently.", "CONCURRENCY_CONFLICT");

            if (!await _siteAccessEvaluator.HasSiteAccessAsync(ctx.TenantId, ctx.MembershipId, ctx.Role, wo.SiteId, ct))
                return WorkOrderOperationResult<WorkOrderResponse>.Forbidden("You do not have site access for this work order.", "SITE_ACCESS_DENIED");

            var isManager = TenantRolePermissionMap.HasPermission(ctx.Role, PermissionCatalog.Tenant.WorkOrdersManage);
            if (!isManager && wo.AssignedToUserId != ctx.UserId)
                return WorkOrderOperationResult<WorkOrderResponse>.Forbidden("Only the assigned technician or a manager can execute this work order.", "NOT_ASSIGNED_TECHNICIAN");

            if (!string.IsNullOrWhiteSpace(wo.SafetyGuidelines))
            {
                var currentHash = WorkOrderSafetyAcknowledgement.ComputeSafetySnapshotHash(wo.SafetyGuidelines);
                var acknowledged = await _dbContext.WorkOrderSafetyAcknowledgements.AsNoTracking()
                    .AnyAsync(a => a.TenantId == ctx.TenantId &&
                                   a.WorkOrderId == wo.Id &&
                                   a.TechnicianUserId == ctx.UserId &&
                                   a.SafetySnapshotHash == currentHash &&
                                   a.IsConfirmed, ct);
                if (!acknowledged)
                {
                    return WorkOrderOperationResult<WorkOrderResponse>.Validation(
                        "Safety guidelines must be acknowledged before submitting work order resolution.",
                        "SAFETY_ACKNOWLEDGEMENT_REQUIRED");
                }
            }

            var prevStatus = wo.Status;
            var now = _timeProvider.GetUtcNow().UtcDateTime;
            var reason = mutate(wo, ctx.UserId, now);

            _dbContext.WorkOrderHistories.Add(WorkOrderHistory.Record(
                ctx.TenantId, wo.Id, ctx.UserId, action,
                prevStatus, wo.Status, wo.AssignedToUserId, wo.AssignedToUserId, reason, now, wo.Version, correlationId));
            _dbContext.TenantAuditEvents.Add(TenantAuditEvent.Create(
                ctx.TenantId, ctx.UserId, auditAction, prevStatus.ToString(), wo.Status.ToString(),
                $"{auditAction} on {wo.ReferenceNumber} v{wo.Version}", now));

            var mappedEventType = action switch
            {
                WorkOrderAction.Started => NotificationEventTypes.WorkOrderStarted,
                WorkOrderAction.Held => NotificationEventTypes.WorkOrderOnHold,
                WorkOrderAction.Resumed => NotificationEventTypes.WorkOrderResumed,
                WorkOrderAction.ResolutionSubmitted => NotificationEventTypes.WorkOrderResolutionSubmitted,
                WorkOrderAction.VerifiedAndClosed => NotificationEventTypes.WorkOrderVerifiedClosed,
                _ => null
            };
            if (mappedEventType is not null)
            {
                _outboxWriter?.EnqueueWorkOrderEvent(
                    ctx.TenantId,
                    mappedEventType,
                    $"wo:{wo.Id}:{mappedEventType}:v{wo.Version}",
                    wo.SiteId,
                    wo.Id,
                    wo.ReferenceNumber,
                    wo.Title,
                    wo.Priority.ToString(),
                    wo.Status.ToString(),
                    wo.AssignedToUserId,
                    ctx.UserId,
                    correlationId,
                    now);
            }

            await _dbContext.SaveChangesAsync(ct);
            var mapped = await MapWorkOrdersAsync(ctx.TenantId, new[] { wo }, ct);
            return WorkOrderOperationResult<WorkOrderResponse>.Ok(mapped[0]);
        }, ct);
    }

    private async Task<WorkOrderOperationResult<T>?> ValidateActiveLocationAsync<T>(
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
        if (site is null) return WorkOrderOperationResult<T>.NotFound("Site was not found.", "SITE_NOT_FOUND");
        if (site.Status != FacilityLifecycleStatus.Active)
            return WorkOrderOperationResult<T>.Conflict("Cannot create a work order for an archived site.", "LOCATION_ARCHIVED");

        if (buildingId.HasValue)
        {
            var bld = await _dbContext.Buildings.AsNoTracking()
                .FirstOrDefaultAsync(b => b.TenantId == tenantId && b.Id == buildingId.Value && b.SiteId == siteId, ct);
            if (bld is null) return WorkOrderOperationResult<T>.NotFound("Building was not found in the specified site.", "BUILDING_NOT_FOUND");
            if (bld.Status != FacilityLifecycleStatus.Active)
                return WorkOrderOperationResult<T>.Conflict("Cannot create a work order for an archived building.", "LOCATION_ARCHIVED");
        }

        if (floorId.HasValue)
        {
            var flr = await _dbContext.Floors.AsNoTracking()
                .FirstOrDefaultAsync(f => f.TenantId == tenantId && f.Id == floorId.Value && f.BuildingId == buildingId!.Value && f.SiteId == siteId, ct);
            if (flr is null) return WorkOrderOperationResult<T>.NotFound("Floor was not found in the specified building.", "FLOOR_NOT_FOUND");
            if (flr.Status != FacilityLifecycleStatus.Active)
                return WorkOrderOperationResult<T>.Conflict("Cannot create a work order for an archived floor.", "LOCATION_ARCHIVED");
        }

        if (facilityUnitId.HasValue)
        {
            var unit = await _dbContext.FacilityUnits.AsNoTracking()
                .FirstOrDefaultAsync(u => u.TenantId == tenantId && u.Id == facilityUnitId.Value && u.FloorId == floorId!.Value && u.BuildingId == buildingId!.Value && u.SiteId == siteId, ct);
            if (unit is null) return WorkOrderOperationResult<T>.NotFound("Facility unit was not found on the specified floor.", "UNIT_NOT_FOUND");
            if (unit.Status != FacilityLifecycleStatus.Active)
                return WorkOrderOperationResult<T>.Conflict("Cannot create a work order for an archived facility unit.", "LOCATION_ARCHIVED");
        }

        return null;
    }

    private async Task<List<WorkOrderResponse>> MapWorkOrdersAsync(
        Guid tenantId,
        IReadOnlyList<WorkOrder> workOrders,
        CancellationToken ct)
    {
        if (workOrders.Count == 0) return new List<WorkOrderResponse>();

        var siteIds = workOrders.Select(w => w.SiteId).Distinct().ToList();
        var assetIds = workOrders.Where(w => w.AssetId.HasValue).Select(w => w.AssetId!.Value).Distinct().ToList();

        var sites = await _dbContext.Sites.AsNoTracking()
            .Where(s => s.TenantId == tenantId && siteIds.Contains(s.Id))
            .ToDictionaryAsync(s => s.Id, ct);
        var assets = assetIds.Count == 0 ? new Dictionary<Guid, Asset>() :
            await _dbContext.Assets.AsNoTracking()
                .Where(a => a.TenantId == tenantId && assetIds.Contains(a.Id))
                .ToDictionaryAsync(a => a.Id, ct);

        return workOrders.Select(w =>
        {
            sites.TryGetValue(w.SiteId, out var site);
            Asset? asset = w.AssetId.HasValue && assets.TryGetValue(w.AssetId.Value, out var aVal) ? aVal : null;
            return new WorkOrderResponse(
                w.Id, w.TenantId, w.ReferenceNumber, w.Title, w.Description,
                w.Category.ToString(), w.Priority.ToString(), w.Status.ToString(),
                w.RequesterUserId, w.AssignedToUserId,
                w.SiteId, site?.Code ?? string.Empty, site?.Name ?? string.Empty,
                w.BuildingId, w.FloorId, w.FacilityUnitId,
                w.AssetId, asset?.AssetTag, asset?.Name,
                w.ReportedAtUtc, w.TriagedAtUtc, w.AssignedAtUtc,
                w.ScheduledStartAtUtc, w.ScheduledDueAtUtc, w.ActualStartedAtUtc,
                w.CompletedAtUtc, w.VerifiedAtUtc, w.VerifiedByUserId, w.ClosedAtUtc, w.CancelledAtUtc,
                w.ResolutionSummary, w.VerificationNotes, w.CancellationReason, w.HoldReason, w.ReopenReason,
                w.LaborMinutes, w.LaborCost, w.PartsCost,
                w.CreatedAtUtc, w.UpdatedAtUtc, w.Version,
                w.MaintenanceScheduleId, w.MaintenanceScheduleOccurrenceId, w.AssignedTeamId,
                w.SafetyGuidelines, w.ChecklistSnapshotJson);
        }).ToList();
    }
}

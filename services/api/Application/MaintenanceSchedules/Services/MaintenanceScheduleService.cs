namespace MaintenX.Api.Application.MaintenanceSchedules.Services;

using System.Data;
using MaintenX.Api.Application.Authorization.Services;
using MaintenX.Api.Application.Facilities.Contracts;
using MaintenX.Api.Application.MaintenanceSchedules.Contracts;
using MaintenX.Api.Application.WorkOrders.Services;
using MaintenX.Api.Domain.Assets;
using MaintenX.Api.Domain.Authorization;
using MaintenX.Api.Domain.Facilities;
using MaintenX.Api.Domain.MaintenanceSchedules;
using MaintenX.Api.Domain.Tenants;
using MaintenX.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

public interface IMaintenanceScheduleService
{
    Task<MaintenanceOperationResult<PagedResult<MaintenanceScheduleResponse>>> ListSchedulesAsync(
        MaintenanceScheduleQueryParameters query,
        CancellationToken ct = default);

    Task<MaintenanceOperationResult<MaintenanceScheduleResponse>> GetScheduleAsync(Guid scheduleId, CancellationToken ct = default);
    Task<MaintenanceOperationResult<MaintenanceScheduleResponse>> CreateScheduleAsync(CreateMaintenanceScheduleRequest request, CancellationToken ct = default);
    Task<MaintenanceOperationResult<MaintenanceScheduleResponse>> UpdateScheduleAsync(Guid scheduleId, UpdateMaintenanceScheduleRequest request, CancellationToken ct = default);
    Task<MaintenanceOperationResult<MaintenanceScheduleResponse>> ActivateScheduleAsync(Guid scheduleId, long expectedVersion, CancellationToken ct = default);
    Task<MaintenanceOperationResult<MaintenanceScheduleResponse>> PauseScheduleAsync(Guid scheduleId, long expectedVersion, CancellationToken ct = default);
    Task<MaintenanceOperationResult<MaintenanceScheduleResponse>> ResumeScheduleAsync(Guid scheduleId, long expectedVersion, CancellationToken ct = default);
    Task<MaintenanceOperationResult<MaintenanceScheduleResponse>> ArchiveScheduleAsync(Guid scheduleId, long expectedVersion, CancellationToken ct = default);
    Task<MaintenanceOperationResult<IReadOnlyList<DateTime>>> PreviewUpcomingAsync(Guid scheduleId, int count = 10, CancellationToken ct = default);
    Task<MaintenanceOperationResult<PagedResult<MaintenanceScheduleOccurrenceResponse>>> ListOccurrencesAsync(Guid scheduleId, int page = 1, int pageSize = 25, CancellationToken ct = default);
}

public sealed class MaintenanceScheduleService : IMaintenanceScheduleService
{
    private readonly MaintenXDbContext _dbContext;
    private readonly ITenantPermissionEvaluator _permissionEvaluator;
    private readonly ISiteAccessEvaluator _siteAccessEvaluator;
    private readonly ICalendarRecurrenceEngine _recurrenceEngine;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<MaintenanceScheduleService> _logger;

    public MaintenanceScheduleService(
        MaintenXDbContext dbContext,
        ITenantPermissionEvaluator permissionEvaluator,
        ISiteAccessEvaluator siteAccessEvaluator,
        ICalendarRecurrenceEngine recurrenceEngine,
        TimeProvider timeProvider,
        ILogger<MaintenanceScheduleService> logger)
    {
        _dbContext = dbContext ?? throw new ArgumentNullException(nameof(dbContext));
        _permissionEvaluator = permissionEvaluator ?? throw new ArgumentNullException(nameof(permissionEvaluator));
        _siteAccessEvaluator = siteAccessEvaluator ?? throw new ArgumentNullException(nameof(siteAccessEvaluator));
        _recurrenceEngine = recurrenceEngine ?? throw new ArgumentNullException(nameof(recurrenceEngine));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    private sealed record AuthCtx(Guid TenantId, Guid UserId, Guid MembershipId, TenantMembershipRole Role);

    private async Task<(bool Allowed, AuthCtx Ctx, MaintenanceOperationResult<T>? Error)> AuthorizeAsync<T>(
        PermissionKey permission,
        CancellationToken ct)
    {
        var eval = await _permissionEvaluator.EvaluateAsync(permission, cancellationToken: ct);
        if (!eval.IsAllowed || !eval.TenantId.HasValue || !eval.UserId.HasValue || !eval.MembershipId.HasValue || !eval.TenantRole.HasValue)
        {
            return (false, default!, MaintenanceOperationResult<T>.Forbidden(
                eval.DenialReason ?? "You do not have permission to perform this preventive maintenance operation."));
        }

        return (true, new AuthCtx(eval.TenantId.Value, eval.UserId.Value, eval.MembershipId.Value, eval.TenantRole.Value), null);
    }

    public async Task<MaintenanceOperationResult<PagedResult<MaintenanceScheduleResponse>>> ListSchedulesAsync(
        MaintenanceScheduleQueryParameters query,
        CancellationToken ct = default)
    {
        var (ok, ctx, err) = await AuthorizeAsync<PagedResult<MaintenanceScheduleResponse>>(PermissionCatalog.Tenant.MaintenanceSchedulesRead, ct);
        if (!ok) return err!;

        var page = query.Page < 1 ? 1 : query.Page;
        var pageSize = query.PageSize < 1 ? 25 : Math.Min(query.PageSize, 100);

        var authorizedSites = await _siteAccessEvaluator.GetAuthorizedSiteIdsAsync(ctx.TenantId, ctx.MembershipId, ctx.Role, ct);
        if (authorizedSites is not null && authorizedSites.Count == 0)
        {
            return MaintenanceOperationResult<PagedResult<MaintenanceScheduleResponse>>.Ok(
                new PagedResult<MaintenanceScheduleResponse>(Array.Empty<MaintenanceScheduleResponse>(), page, pageSize, 0));
        }

        var q = _dbContext.MaintenanceSchedules.AsNoTracking().Where(s => s.TenantId == ctx.TenantId);
        if (authorizedSites is not null) q = q.Where(s => authorizedSites.Contains(s.SiteId));
        if (query.SiteId.HasValue) q = q.Where(s => s.SiteId == query.SiteId.Value);
        if (query.AssetId.HasValue) q = q.Where(s => s.AssetId == query.AssetId.Value);
        if (query.Status.HasValue) q = q.Where(s => s.Status == query.Status.Value);
        if (query.RecurrenceType.HasValue) q = q.Where(s => s.RecurrenceType == query.RecurrenceType.Value);
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var term = query.Search.Trim().ToLowerInvariant();
            q = q.Where(s => s.Title.ToLower().Contains(term) || s.Code.ToLower().Contains(term));
        }

        var total = await q.CountAsync(ct);
        var items = await q.OrderBy(s => s.Code).ThenBy(s => s.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(ct);

        return MaintenanceOperationResult<PagedResult<MaintenanceScheduleResponse>>.Ok(
            new PagedResult<MaintenanceScheduleResponse>(items.Select(MapSchedule).ToList(), page, pageSize, total));
    }

    public async Task<MaintenanceOperationResult<MaintenanceScheduleResponse>> GetScheduleAsync(Guid scheduleId, CancellationToken ct = default)
    {
        var (ok, ctx, err) = await AuthorizeAsync<MaintenanceScheduleResponse>(PermissionCatalog.Tenant.MaintenanceSchedulesRead, ct);
        if (!ok) return err!;

        var sched = await _dbContext.MaintenanceSchedules.AsNoTracking()
            .FirstOrDefaultAsync(s => s.TenantId == ctx.TenantId && s.Id == scheduleId, ct);
        if (sched is null) return MaintenanceOperationResult<MaintenanceScheduleResponse>.NotFound("Maintenance schedule was not found.");

        if (!await _siteAccessEvaluator.HasSiteAccessAsync(ctx.TenantId, ctx.MembershipId, ctx.Role, sched.SiteId, ct))
            return MaintenanceOperationResult<MaintenanceScheduleResponse>.Forbidden("You do not have site access for this schedule.", "SITE_ACCESS_DENIED");

        return MaintenanceOperationResult<MaintenanceScheduleResponse>.Ok(MapSchedule(sched));
    }

    public async Task<MaintenanceOperationResult<MaintenanceScheduleResponse>> CreateScheduleAsync(
        CreateMaintenanceScheduleRequest request,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var (ok, ctx, err) = await AuthorizeAsync<MaintenanceScheduleResponse>(PermissionCatalog.Tenant.MaintenanceSchedulesManage, ct);
        if (!ok) return err!;

        var strategy = _dbContext.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(async () =>
        {
            await using var tx = await _dbContext.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
            try
            {
                var lockKey = BitConverter.ToInt64(ctx.TenantId.ToByteArray(), 0) ^ 0x5A4B3C2D1E0FL;
                await _dbContext.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock({lockKey});", ct);

                if (!await _siteAccessEvaluator.HasSiteAccessAsync(ctx.TenantId, ctx.MembershipId, ctx.Role, request.SiteId, ct))
                {
                    await tx.RollbackAsync(ct);
                    return MaintenanceOperationResult<MaintenanceScheduleResponse>.Forbidden("You do not have site access for this site.", "SITE_ACCESS_DENIED");
                }

                var refErr = await ValidateTargetAndReferencesAsync<MaintenanceScheduleResponse>(
                    ctx.TenantId, request.SiteId, request.BuildingId, request.FloorId, request.FacilityUnitId,
                    request.AssetId, request.ChecklistId, request.DefaultTechnicianTeamId, request.DefaultAssignedToUserId, ct);
                if (refErr is not null)
                {
                    await tx.RollbackAsync(ct);
                    return refErr;
                }

                var normalizedCode = MaintenanceSchedule.NormalizeAndValidateCode(request.Code);
                var dup = await _dbContext.MaintenanceSchedules.AsNoTracking()
                    .AnyAsync(s => s.TenantId == ctx.TenantId && s.Code == normalizedCode, ct);
                if (dup)
                {
                    await tx.RollbackAsync(ct);
                    return MaintenanceOperationResult<MaintenanceScheduleResponse>.Conflict($"Schedule code '{normalizedCode}' already exists.", "DUPLICATE_CODE");
                }

                var now = _timeProvider.GetUtcNow().UtcDateTime;
                MaintenanceSchedule schedule;
                if (request.RecurrenceType == MaintenanceRecurrenceType.Calendar)
                {
                    if (request.CalendarRule is null)
                    {
                        await tx.RollbackAsync(ct);
                        return MaintenanceOperationResult<MaintenanceScheduleResponse>.Validation("CalendarRule is required for calendar schedules.");
                    }

                    var calRule = CalendarRecurrenceRule.Create(
                        request.CalendarRule.Frequency, request.CalendarRule.Interval, request.CalendarRule.DaysOfWeekMask,
                        request.CalendarRule.DayOfMonth, request.CalendarRule.MonthOfYear, request.CalendarRule.TimeOfDayMinutes,
                        request.CalendarRule.TimeZoneId, request.CalendarRule.MaxCatchUpOccurrences);

                    var initialDue = _recurrenceEngine.ComputeInitialDueAtUtc(calRule, request.StartAtUtc, request.EndAtUtc);
                    schedule = MaintenanceSchedule.CreateCalendar(
                        ctx.TenantId, normalizedCode, request.Title, request.Description, request.SafetyGuidelines,
                        request.WorkOrderCategory, request.WorkOrderPriority, request.EstimatedDurationMinutes, request.LeadTimeDays,
                        request.SiteId, request.BuildingId, request.FloorId, request.FacilityUnitId, request.AssetId,
                        request.ChecklistId, request.DefaultTechnicianTeamId, request.DefaultAssignedToUserId,
                        calRule, request.StartAtUtc, request.EndAtUtc, ctx.UserId, now,
                        request.ActivateImmediately, initialDue);
                }
                else
                {
                    if (request.RuntimeRule is null)
                    {
                        await tx.RollbackAsync(ct);
                        return MaintenanceOperationResult<MaintenanceScheduleResponse>.Validation("RuntimeRule is required for runtime schedules.");
                    }
                    if (!request.AssetId.HasValue || request.AssetId.Value == Guid.Empty)
                    {
                        await tx.RollbackAsync(ct);
                        return MaintenanceOperationResult<MaintenanceScheduleResponse>.Validation("AssetId is required for runtime schedules.");
                    }

                    var runRule = RuntimeRecurrenceRule.Create(
                        request.RuntimeRule.MeterUnit, request.RuntimeRule.ThresholdInterval,
                        request.RuntimeRule.StartingBaselineReading, request.RuntimeRule.MaxOccurrencesPerBatch);

                    schedule = MaintenanceSchedule.CreateRuntime(
                        ctx.TenantId, normalizedCode, request.Title, request.Description, request.SafetyGuidelines,
                        request.WorkOrderCategory, request.WorkOrderPriority, request.EstimatedDurationMinutes,
                        request.SiteId, request.BuildingId, request.FloorId, request.FacilityUnitId, request.AssetId.Value,
                        request.ChecklistId, request.DefaultTechnicianTeamId, request.DefaultAssignedToUserId,
                        runRule, request.StartAtUtc, request.EndAtUtc, ctx.UserId, now,
                        request.ActivateImmediately);
                }

                _dbContext.MaintenanceSchedules.Add(schedule);
                _dbContext.TenantAuditEvents.Add(TenantAuditEvent.Create(
                    ctx.TenantId, ctx.UserId, "MaintenanceScheduleCreated", "None", schedule.Status.ToString(),
                    $"Created PM schedule {schedule.Id} ({schedule.Code})", now));

                await _dbContext.SaveChangesAsync(ct);
                await tx.CommitAsync(ct);
                return MaintenanceOperationResult<MaintenanceScheduleResponse>.Ok(MapSchedule(schedule));
            }
            catch (Exception ex) when (ex is ArgumentException or ArgumentOutOfRangeException)
            {
                await tx.RollbackAsync(ct);
                return MaintenanceOperationResult<MaintenanceScheduleResponse>.Validation(ex.Message);
            }
            catch (DbUpdateException ex)
            {
                await tx.RollbackAsync(ct);
                _logger.LogWarning(ex, "Database conflict creating schedule for Tenant {TenantId}.", ctx.TenantId);
                return MaintenanceOperationResult<MaintenanceScheduleResponse>.Conflict("Maintenance schedule constraint conflict.", "CONSTRAINT_CONFLICT");
            }
        });
    }

    public async Task<MaintenanceOperationResult<MaintenanceScheduleResponse>> UpdateScheduleAsync(
        Guid scheduleId,
        UpdateMaintenanceScheduleRequest request,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var (ok, ctx, err) = await AuthorizeAsync<MaintenanceScheduleResponse>(PermissionCatalog.Tenant.MaintenanceSchedulesManage, ct);
        if (!ok) return err!;

        var strategy = _dbContext.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(async () =>
        {
            await using var tx = await _dbContext.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
            var schedule = await _dbContext.MaintenanceSchedules
                .FirstOrDefaultAsync(s => s.TenantId == ctx.TenantId && s.Id == scheduleId, ct);
            if (schedule is null)
            {
                await tx.RollbackAsync(ct);
                return MaintenanceOperationResult<MaintenanceScheduleResponse>.NotFound("Maintenance schedule was not found.");
            }
            if (!await _siteAccessEvaluator.HasSiteAccessAsync(ctx.TenantId, ctx.MembershipId, ctx.Role, schedule.SiteId, ct))
            {
                await tx.RollbackAsync(ct);
                return MaintenanceOperationResult<MaintenanceScheduleResponse>.Forbidden("You do not have site access for this schedule.", "SITE_ACCESS_DENIED");
            }
            if (schedule.Version != request.ExpectedVersion)
            {
                await tx.RollbackAsync(ct);
                return MaintenanceOperationResult<MaintenanceScheduleResponse>.Conflict("Maintenance schedule was modified concurrently.", "CONCURRENCY_CONFLICT");
            }

            var refErr = await ValidateTargetAndReferencesAsync<MaintenanceScheduleResponse>(
                ctx.TenantId, schedule.SiteId, schedule.BuildingId, schedule.FloorId, schedule.FacilityUnitId,
                schedule.AssetId, request.ChecklistId, request.DefaultTechnicianTeamId, request.DefaultAssignedToUserId, ct);
            if (refErr is not null)
            {
                await tx.RollbackAsync(ct);
                return refErr;
            }

            var now = _timeProvider.GetUtcNow().UtcDateTime;
            try
            {
                schedule.UpdateMetadata(
                    request.Title, request.Description, request.SafetyGuidelines,
                    request.WorkOrderCategory, request.WorkOrderPriority, request.EstimatedDurationMinutes,
                    request.LeadTimeDays, request.ChecklistId, request.DefaultTechnicianTeamId,
                    request.DefaultAssignedToUserId, request.EndAtUtc, now);

                if (request.CalendarRule is not null)
                {
                    var calRule = CalendarRecurrenceRule.Create(
                        request.CalendarRule.Frequency, request.CalendarRule.Interval, request.CalendarRule.DaysOfWeekMask,
                        request.CalendarRule.DayOfMonth, request.CalendarRule.MonthOfYear, request.CalendarRule.TimeOfDayMinutes,
                        request.CalendarRule.TimeZoneId, request.CalendarRule.MaxCatchUpOccurrences);
                    var nextDue = _recurrenceEngine.ComputeResumeDueAtUtc(calRule, schedule.StartAtUtc, schedule.EndAtUtc, now);
                    schedule.UpdateCalendarRule(calRule, nextDue, now);
                }

                if (request.RuntimeRule is not null)
                {
                    var runRule = RuntimeRecurrenceRule.Create(
                        request.RuntimeRule.MeterUnit, request.RuntimeRule.ThresholdInterval,
                        request.RuntimeRule.StartingBaselineReading, request.RuntimeRule.MaxOccurrencesPerBatch);
                    schedule.UpdateRuntimeRule(runRule, null, now);
                }
            }
            catch (ArgumentException ex)
            {
                await tx.RollbackAsync(ct);
                return MaintenanceOperationResult<MaintenanceScheduleResponse>.Validation(ex.Message);
            }
            catch (InvalidOperationException ex)
            {
                await tx.RollbackAsync(ct);
                return MaintenanceOperationResult<MaintenanceScheduleResponse>.Conflict(ex.Message, "INVALID_STATE");
            }

            _dbContext.TenantAuditEvents.Add(TenantAuditEvent.Create(
                ctx.TenantId, ctx.UserId, "MaintenanceScheduleUpdated", schedule.Status.ToString(), schedule.Status.ToString(),
                $"Updated PM schedule {schedule.Id} ({schedule.Code}) v{schedule.Version}", now));

            await _dbContext.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return MaintenanceOperationResult<MaintenanceScheduleResponse>.Ok(MapSchedule(schedule));
        });
    }

    public Task<MaintenanceOperationResult<MaintenanceScheduleResponse>> ActivateScheduleAsync(Guid scheduleId, long expectedVersion, CancellationToken ct = default) =>
        TransitionLifecycleAsync(scheduleId, expectedVersion, "Activate", (s, now) =>
        {
            var nextDue = s.RecurrenceType == MaintenanceRecurrenceType.Calendar
                ? _recurrenceEngine.ComputeResumeDueAtUtc(s.CalendarRule!, s.StartAtUtc, s.EndAtUtc, s.StartAtUtc > now ? s.StartAtUtc : now)
                : null;
            s.Activate(nextDue, now);
            return true;
        }, ct);

    public Task<MaintenanceOperationResult<MaintenanceScheduleResponse>> PauseScheduleAsync(Guid scheduleId, long expectedVersion, CancellationToken ct = default) =>
        TransitionLifecycleAsync(scheduleId, expectedVersion, "Pause", (s, now) => s.Pause(now), ct);

    public Task<MaintenanceOperationResult<MaintenanceScheduleResponse>> ResumeScheduleAsync(Guid scheduleId, long expectedVersion, CancellationToken ct = default) =>
        TransitionLifecycleAsync(scheduleId, expectedVersion, "Resume", (s, now) =>
        {
            var nextDue = s.RecurrenceType == MaintenanceRecurrenceType.Calendar
                ? _recurrenceEngine.ComputeResumeDueAtUtc(s.CalendarRule!, s.StartAtUtc, s.EndAtUtc, now)
                : null;
            return s.Resume(nextDue, now);
        }, ct);

    public Task<MaintenanceOperationResult<MaintenanceScheduleResponse>> ArchiveScheduleAsync(Guid scheduleId, long expectedVersion, CancellationToken ct = default) =>
        TransitionLifecycleAsync(scheduleId, expectedVersion, "Archive", (s, now) => s.Archive(now), ct);

    public async Task<MaintenanceOperationResult<IReadOnlyList<DateTime>>> PreviewUpcomingAsync(Guid scheduleId, int count = 10, CancellationToken ct = default)
    {
        var (ok, ctx, err) = await AuthorizeAsync<IReadOnlyList<DateTime>>(PermissionCatalog.Tenant.MaintenanceSchedulesRead, ct);
        if (!ok) return err!;

        var sched = await _dbContext.MaintenanceSchedules.AsNoTracking()
            .FirstOrDefaultAsync(s => s.TenantId == ctx.TenantId && s.Id == scheduleId, ct);
        if (sched is null) return MaintenanceOperationResult<IReadOnlyList<DateTime>>.NotFound("Maintenance schedule was not found.");
        if (!await _siteAccessEvaluator.HasSiteAccessAsync(ctx.TenantId, ctx.MembershipId, ctx.Role, sched.SiteId, ct))
            return MaintenanceOperationResult<IReadOnlyList<DateTime>>.Forbidden("You do not have site access for this schedule.", "SITE_ACCESS_DENIED");

        if (sched.RecurrenceType != MaintenanceRecurrenceType.Calendar || sched.CalendarRule is null || sched.Status == MaintenanceScheduleStatus.Archived)
            return MaintenanceOperationResult<IReadOnlyList<DateTime>>.Ok(Array.Empty<DateTime>());

        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var preview = _recurrenceEngine.PreviewUpcoming(sched.CalendarRule, sched.NextDueAtUtc, sched.StartAtUtc, sched.EndAtUtc, now, count);
        return MaintenanceOperationResult<IReadOnlyList<DateTime>>.Ok(preview);
    }

    public async Task<MaintenanceOperationResult<PagedResult<MaintenanceScheduleOccurrenceResponse>>> ListOccurrencesAsync(
        Guid scheduleId,
        int page = 1,
        int pageSize = 25,
        CancellationToken ct = default)
    {
        var (ok, ctx, err) = await AuthorizeAsync<PagedResult<MaintenanceScheduleOccurrenceResponse>>(PermissionCatalog.Tenant.MaintenanceSchedulesRead, ct);
        if (!ok) return err!;

        var sched = await _dbContext.MaintenanceSchedules.AsNoTracking()
            .Where(s => s.TenantId == ctx.TenantId && s.Id == scheduleId)
            .Select(s => new { s.Id, s.SiteId })
            .FirstOrDefaultAsync(ct);
        if (sched is null) return MaintenanceOperationResult<PagedResult<MaintenanceScheduleOccurrenceResponse>>.NotFound("Maintenance schedule was not found.");
        if (!await _siteAccessEvaluator.HasSiteAccessAsync(ctx.TenantId, ctx.MembershipId, ctx.Role, sched.SiteId, ct))
            return MaintenanceOperationResult<PagedResult<MaintenanceScheduleOccurrenceResponse>>.Forbidden("You do not have site access for this schedule.", "SITE_ACCESS_DENIED");

        var normPage = page < 1 ? 1 : page;
        var normSize = pageSize < 1 ? 25 : Math.Min(pageSize, 100);
        var q = _dbContext.MaintenanceScheduleOccurrences.AsNoTracking()
            .Where(o => o.TenantId == ctx.TenantId && o.ScheduleId == scheduleId)
            .OrderByDescending(o => o.SequenceNumber);

        var total = await q.CountAsync(ct);
        var items = await q.Skip((normPage - 1) * normSize).Take(normSize)
            .Select(o => new MaintenanceScheduleOccurrenceResponse(
                o.Id, o.ScheduleId, o.OccurrenceKey, o.SequenceNumber, o.ScheduledDueAtUtc,
                o.TriggerMeterValue, o.Status.ToString(), o.GeneratedWorkOrderId, o.FailureReason,
                o.CreatedAtUtc, o.ProcessedAtUtc))
            .ToListAsync(ct);

        return MaintenanceOperationResult<PagedResult<MaintenanceScheduleOccurrenceResponse>>.Ok(
            new PagedResult<MaintenanceScheduleOccurrenceResponse>(items, normPage, normSize, total));
    }

    private async Task<MaintenanceOperationResult<MaintenanceScheduleResponse>> TransitionLifecycleAsync(
        Guid scheduleId,
        long expectedVersion,
        string actionName,
        Func<MaintenanceSchedule, DateTime, bool> mutate,
        CancellationToken ct)
    {
        var (ok, ctx, err) = await AuthorizeAsync<MaintenanceScheduleResponse>(PermissionCatalog.Tenant.MaintenanceSchedulesManage, ct);
        if (!ok) return err!;

        var sched = await _dbContext.MaintenanceSchedules.FirstOrDefaultAsync(s => s.TenantId == ctx.TenantId && s.Id == scheduleId, ct);
        if (sched is null) return MaintenanceOperationResult<MaintenanceScheduleResponse>.NotFound("Maintenance schedule was not found.");
        if (!await _siteAccessEvaluator.HasSiteAccessAsync(ctx.TenantId, ctx.MembershipId, ctx.Role, sched.SiteId, ct))
            return MaintenanceOperationResult<MaintenanceScheduleResponse>.Forbidden("You do not have site access for this schedule.", "SITE_ACCESS_DENIED");
        if (sched.Version != expectedVersion)
            return MaintenanceOperationResult<MaintenanceScheduleResponse>.Conflict("Maintenance schedule was modified concurrently.", "CONCURRENCY_CONFLICT");

        var prevStatus = sched.Status;
        var now = _timeProvider.GetUtcNow().UtcDateTime;
        try
        {
            if (mutate(sched, now))
            {
                _dbContext.TenantAuditEvents.Add(TenantAuditEvent.Create(
                    ctx.TenantId, ctx.UserId, $"MaintenanceSchedule{actionName}d", prevStatus.ToString(), sched.Status.ToString(),
                    $"{actionName}d PM schedule {sched.Id} ({sched.Code}) v{sched.Version}", now));
                await _dbContext.SaveChangesAsync(ct);
            }

            return MaintenanceOperationResult<MaintenanceScheduleResponse>.Ok(MapSchedule(sched));
        }
        catch (InvalidOperationException ex)
        {
            return MaintenanceOperationResult<MaintenanceScheduleResponse>.Conflict(ex.Message, "INVALID_STATE");
        }
    }

    private async Task<MaintenanceOperationResult<T>?> ValidateTargetAndReferencesAsync<T>(
        Guid tenantId,
        Guid siteId,
        Guid? buildingId,
        Guid? floorId,
        Guid? facilityUnitId,
        Guid? assetId,
        Guid? checklistId,
        Guid? teamId,
        Guid? assignedUserId,
        CancellationToken ct)
    {
        var site = await _dbContext.Sites.AsNoTracking().FirstOrDefaultAsync(s => s.TenantId == tenantId && s.Id == siteId, ct);
        if (site is null) return MaintenanceOperationResult<T>.NotFound("Site was not found.");
        if (site.Status != FacilityLifecycleStatus.Active) return MaintenanceOperationResult<T>.Conflict("Site is archived.", "PARENT_ARCHIVED");

        if (buildingId.HasValue)
        {
            var b = await _dbContext.Buildings.AsNoTracking().FirstOrDefaultAsync(x => x.TenantId == tenantId && x.Id == buildingId.Value && x.SiteId == siteId, ct);
            if (b is null || b.Status != FacilityLifecycleStatus.Active) return MaintenanceOperationResult<T>.Validation("Invalid or archived building for site.");
        }
        if (floorId.HasValue)
        {
            if (!buildingId.HasValue) return MaintenanceOperationResult<T>.Validation("BuildingId is required when FloorId is specified.");
            var f = await _dbContext.Floors.AsNoTracking().FirstOrDefaultAsync(x => x.TenantId == tenantId && x.Id == floorId.Value && x.BuildingId == buildingId.Value, ct);
            if (f is null || f.Status != FacilityLifecycleStatus.Active) return MaintenanceOperationResult<T>.Validation("Invalid or archived floor for building.");
        }
        if (facilityUnitId.HasValue)
        {
            if (!floorId.HasValue) return MaintenanceOperationResult<T>.Validation("FloorId is required when FacilityUnitId is specified.");
            var u = await _dbContext.FacilityUnits.AsNoTracking().FirstOrDefaultAsync(x => x.TenantId == tenantId && x.Id == facilityUnitId.Value && x.FloorId == floorId.Value, ct);
            if (u is null || u.Status != FacilityLifecycleStatus.Active) return MaintenanceOperationResult<T>.Validation("Invalid or archived unit for floor.");
        }
        if (assetId.HasValue)
        {
            var a = await _dbContext.Assets.AsNoTracking().FirstOrDefaultAsync(x => x.TenantId == tenantId && x.Id == assetId.Value, ct);
            if (a is null || a.Status == AssetStatus.Archived || a.SiteId != siteId)
                return MaintenanceOperationResult<T>.Validation("Asset must exist, be non-archived, and belong to the target site.");
        }
        if (checklistId.HasValue)
        {
            var chk = await _dbContext.MaintenanceChecklists.AsNoTracking().FirstOrDefaultAsync(x => x.TenantId == tenantId && x.Id == checklistId.Value, ct);
            if (chk is null || chk.IsArchived)
                return MaintenanceOperationResult<T>.Validation("Checklist must exist and not be archived.");
        }
        if (teamId.HasValue)
        {
            var team = await _dbContext.TechnicianTeams.AsNoTracking().FirstOrDefaultAsync(x => x.TenantId == tenantId && x.Id == teamId.Value, ct);
            if (team is null || team.Status == TechnicianTeamStatus.Archived || (team.SiteId.HasValue && team.SiteId.Value != siteId))
                return MaintenanceOperationResult<T>.Validation("Technician team must exist, be active, and be eligible for the target site.");
        }
        if (assignedUserId.HasValue)
        {
            var membership = await _dbContext.TenantMemberships.AsNoTracking()
                .FirstOrDefaultAsync(m => m.TenantId == tenantId && m.UserId == assignedUserId.Value && m.Status == TenantMembershipStatus.Active, ct);
            if (membership is null || !await _siteAccessEvaluator.HasSiteAccessAsync(tenantId, membership.Id, membership.Role, siteId, ct))
                return MaintenanceOperationResult<T>.Validation("Default assigned technician must be an active tenant member authorized for the target site.");
        }

        return null;
    }

    internal static MaintenanceScheduleResponse MapSchedule(MaintenanceSchedule s) => new(
        s.Id, s.TenantId, s.Code, s.Title, s.Description, s.SafetyGuidelines,
        s.Status.ToString(), s.RecurrenceType.ToString(),
        s.WorkOrderCategory.ToString(), s.WorkOrderPriority.ToString(),
        s.EstimatedDurationMinutes, s.LeadTimeDays,
        s.SiteId, s.BuildingId, s.FloorId, s.FacilityUnitId, s.AssetId,
        s.ChecklistId, s.DefaultTechnicianTeamId, s.DefaultAssignedToUserId,
        s.CalendarRule is { } cal
            ? new CalendarRecurrenceRuleResponse(cal.Frequency.ToString(), cal.Interval, cal.DaysOfWeekMask, cal.DayOfMonth, cal.MonthOfYear, cal.TimeOfDayMinutes, cal.TimeZoneId, cal.MaxCatchUpOccurrences)
            : null,
        s.RuntimeRule is { } run
            ? new RuntimeRecurrenceRuleResponse(run.MeterUnit.ToString(), run.ThresholdInterval, run.StartingBaselineReading, run.MaxOccurrencesPerBatch)
            : null,
        s.StartAtUtc, s.EndAtUtc, s.NextDueAtUtc, s.LastGeneratedAtUtc, s.LastOccurrenceSequence,
        s.NextRuntimeThreshold, s.RuntimeEpoch, s.PausedAtUtc, s.ArchivedAtUtc,
        s.ConsecutiveFailureCount, s.LastFailureReason, s.CreatedAtUtc, s.UpdatedAtUtc, s.Version);
}

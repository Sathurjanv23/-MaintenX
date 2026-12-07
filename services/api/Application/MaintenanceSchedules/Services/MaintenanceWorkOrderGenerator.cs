namespace MaintenX.Api.Application.MaintenanceSchedules.Services;

using System.Data;
using MaintenX.Api.Application.Authorization.Services;
using MaintenX.Api.Application.MaintenanceSchedules.Contracts;
using MaintenX.Api.Application.WorkOrders.Contracts;
using MaintenX.Api.Application.WorkOrders.Services;
using MaintenX.Api.Domain.Authorization;
using MaintenX.Api.Domain.MaintenanceSchedules;
using MaintenX.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

public static class MaintenanceSystemActors
{
    /// <summary>
    /// Dedicated trusted system actor identifier for automated preventive maintenance generation.
    /// Never impersonates a human user account.
    /// </summary>
    public static readonly Guid PreventiveMaintenanceWorkerId = Guid.Parse("00000000-0000-0000-0000-000000000910");
}

public sealed record ScheduleGenerationBatchResult(
    int GeneratedCount,
    int SkippedCount,
    int FailedCount,
    IReadOnlyList<Guid> GeneratedWorkOrderIds);

public interface IMaintenanceWorkOrderGenerator
{
    Task<ScheduleGenerationBatchResult> ProcessScheduleAsync(
        Guid tenantId,
        Guid scheduleId,
        string? correlationId = null,
        CancellationToken ct = default);

    Task<MaintenanceOperationResult<ScheduleGenerationBatchResult>> GenerateDueNowAsync(
        Guid scheduleId,
        CancellationToken ct = default);
}

public sealed class MaintenanceWorkOrderGenerator : IMaintenanceWorkOrderGenerator
{
    private readonly MaintenXDbContext _dbContext;
    private readonly IWorkOrderService _workOrderService;
    private readonly ICalendarRecurrenceEngine _calendarEngine;
    private readonly ITechnicianTeamService _teamService;
    private readonly ITenantPermissionEvaluator _permissionEvaluator;
    private readonly ISiteAccessEvaluator _siteAccessEvaluator;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<MaintenanceWorkOrderGenerator> _logger;

    public MaintenanceWorkOrderGenerator(
        MaintenXDbContext dbContext,
        IWorkOrderService workOrderService,
        ICalendarRecurrenceEngine calendarEngine,
        ITechnicianTeamService teamService,
        ITenantPermissionEvaluator permissionEvaluator,
        ISiteAccessEvaluator siteAccessEvaluator,
        TimeProvider timeProvider,
        ILogger<MaintenanceWorkOrderGenerator> logger)
    {
        _dbContext = dbContext ?? throw new ArgumentNullException(nameof(dbContext));
        _workOrderService = workOrderService ?? throw new ArgumentNullException(nameof(workOrderService));
        _calendarEngine = calendarEngine ?? throw new ArgumentNullException(nameof(calendarEngine));
        _teamService = teamService ?? throw new ArgumentNullException(nameof(teamService));
        _permissionEvaluator = permissionEvaluator ?? throw new ArgumentNullException(nameof(permissionEvaluator));
        _siteAccessEvaluator = siteAccessEvaluator ?? throw new ArgumentNullException(nameof(siteAccessEvaluator));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public async Task<MaintenanceOperationResult<ScheduleGenerationBatchResult>> GenerateDueNowAsync(
        Guid scheduleId,
        CancellationToken ct = default)
    {
        var eval = await _permissionEvaluator.EvaluateAsync(PermissionCatalog.Tenant.MaintenanceSchedulesManage, cancellationToken: ct);
        if (!eval.IsAllowed || !eval.TenantId.HasValue || !eval.MembershipId.HasValue || !eval.TenantRole.HasValue)
            return MaintenanceOperationResult<ScheduleGenerationBatchResult>.Forbidden(eval.DenialReason ?? "Forbidden");

        var tenantId = eval.TenantId.Value;
        var sched = await _dbContext.MaintenanceSchedules.AsNoTracking()
            .Where(s => s.TenantId == tenantId && s.Id == scheduleId)
            .Select(s => new { s.Id, s.SiteId })
            .FirstOrDefaultAsync(ct);

        if (sched is null)
            return MaintenanceOperationResult<ScheduleGenerationBatchResult>.NotFound("Maintenance schedule was not found.");

        if (!await _siteAccessEvaluator.HasSiteAccessAsync(tenantId, eval.MembershipId.Value, eval.TenantRole.Value, sched.SiteId, ct))
            return MaintenanceOperationResult<ScheduleGenerationBatchResult>.Forbidden("You do not have site access for this schedule.", "SITE_ACCESS_DENIED");

        var result = await ProcessScheduleAsync(tenantId, scheduleId, null, ct);
        return MaintenanceOperationResult<ScheduleGenerationBatchResult>.Ok(result);
    }

    public async Task<ScheduleGenerationBatchResult> ProcessScheduleAsync(
        Guid tenantId,
        Guid scheduleId,
        string? correlationId = null,
        CancellationToken ct = default)
    {
        if (_dbContext.Database.CurrentTransaction is null && _dbContext.Database.IsNpgsql())
        {
            var strategy = _dbContext.Database.CreateExecutionStrategy();
            return await strategy.ExecuteAsync(async () =>
            {
                await using var tx = await _dbContext.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
                var lockKey = PreventiveMaintenancePollingDispatcher.ComputeScheduleLockKey(tenantId, scheduleId);
                if (!await PreventiveMaintenancePollingDispatcher.TryAcquireAdvisoryLockAsync(_dbContext, lockKey, ct))
                {
                    await tx.RollbackAsync(ct);
                    return new ScheduleGenerationBatchResult(0, 1, 0, Array.Empty<Guid>());
                }

                var result = await ProcessScheduleCoreAsync(tenantId, scheduleId, correlationId, ct);
                await tx.CommitAsync(ct);
                return result;
            });
        }

        return await ProcessScheduleCoreAsync(tenantId, scheduleId, correlationId, ct);
    }

    private async Task<ScheduleGenerationBatchResult> ProcessScheduleCoreAsync(
        Guid tenantId,
        Guid scheduleId,
        string? correlationId,
        CancellationToken ct)
    {
        var schedule = await _dbContext.MaintenanceSchedules
            .FirstOrDefaultAsync(s => s.TenantId == tenantId && s.Id == scheduleId, ct);

        if (schedule is null || schedule.Status != MaintenanceScheduleStatus.Active)
        {
            return new ScheduleGenerationBatchResult(0, 0, 0, Array.Empty<Guid>());
        }

        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var generatedIds = new List<Guid>();
        var skipped = 0;
        var failed = 0;

        MaintenanceChecklist? checklist = null;
        if (schedule.ChecklistId.HasValue)
        {
            checklist = await _dbContext.MaintenanceChecklists.AsNoTracking()
                .Include(c => c.Items)
                .FirstOrDefaultAsync(c => c.TenantId == tenantId && c.Id == schedule.ChecklistId.Value && !c.IsArchived, ct);
        }

        var snapshotJson = MaintenanceChecklistService.BuildChecklistSnapshotJson(checklist);
        var safety = CombineSafetyGuidelines(schedule.SafetyGuidelines, checklist?.SafetyGuidelines);

        var (assignedUserId, assignedTeamId, warning) = await _teamService.ResolveEligibleDefaultAssigneeAsync(
            tenantId, schedule.SiteId, schedule.DefaultTechnicianTeamId, schedule.DefaultAssignedToUserId, ct);
        if (warning is not null)
        {
            _logger.LogWarning("PM schedule {ScheduleId} assignee warning: {Warning}", schedule.Id, warning);
        }

        if (schedule.RecurrenceType == MaintenanceRecurrenceType.Calendar && schedule.CalendarRule is { } calRule)
        {
            var cutoff = now.AddDays(schedule.LeadTimeDays);
            var (dueDates, nextDueAfterBatch) = _calendarEngine.CollectDueOccurrences(
                calRule, schedule.NextDueAtUtc, schedule.StartAtUtc, schedule.EndAtUtc, cutoff);

            if (dueDates.Count == 0)
            {
                return new ScheduleGenerationBatchResult(0, 0, 0, Array.Empty<Guid>());
            }

            var seq = schedule.LastOccurrenceSequence;
            foreach (var dueAtUtc in dueDates)
            {
                var occKey = $"CAL:{dueAtUtc:yyyy-MM-ddTHH:mm:ss}Z";
                var existing = await _dbContext.MaintenanceScheduleOccurrences
                    .FirstOrDefaultAsync(o => o.TenantId == tenantId && o.ScheduleId == schedule.Id && o.OccurrenceKey == occKey, ct);

                if (existing is not null && existing.Status == MaintenanceOccurrenceStatus.Generated)
                {
                    skipped++;
                    continue;
                }

                seq++;
                var occ = existing ?? MaintenanceScheduleOccurrence.CreatePending(
                    tenantId, schedule.Id, occKey, seq, dueAtUtc, null, now);
                if (existing is null)
                {
                    _dbContext.MaintenanceScheduleOccurrences.Add(occ);
                    await _dbContext.SaveChangesAsync(ct);
                }

                var cmd = new CreatePreventiveWorkOrderCommand(
                    tenantId, schedule.Id, occ.Id, $"PM:{schedule.Id}:{occKey}",
                    MaintenanceSystemActors.PreventiveMaintenanceWorkerId,
                    $"[PM] {schedule.Title}", schedule.Description,
                    schedule.WorkOrderCategory, schedule.WorkOrderPriority,
                    schedule.SiteId, schedule.BuildingId, schedule.FloorId, schedule.FacilityUnitId, schedule.AssetId,
                    dueAtUtc, dueAtUtc, assignedUserId, assignedTeamId, safety, snapshotJson, correlationId);

                var woRes = await _workOrderService.CreateFromMaintenanceScheduleAsync(cmd, ct);
                if (woRes.IsSuccess && woRes.Data is not null)
                {
                    occ.MarkGenerated(woRes.Data.Id, now);
                    generatedIds.Add(woRes.Data.Id);
                    schedule.RecordGeneratedOccurrence(nextDueAfterBatch, seq, now);
                }
                else
                {
                    var errMsg = woRes.ErrorMessage ?? "Failed to generate work order.";
                    occ.MarkFailed(errMsg, now);
                    schedule.RecordGenerationFailure(errMsg, now);
                    failed++;
                }

                await _dbContext.SaveChangesAsync(ct);
            }
        }
        else if (schedule.RecurrenceType == MaintenanceRecurrenceType.Runtime)
        {
            var pending = await _dbContext.MaintenanceScheduleOccurrences
                .Where(o => o.TenantId == tenantId && o.ScheduleId == schedule.Id && o.Status == MaintenanceOccurrenceStatus.Pending)
                .OrderBy(o => o.SequenceNumber)
                .Take(20)
                .ToListAsync(ct);

            foreach (var occ in pending)
            {
                var cmd = new CreatePreventiveWorkOrderCommand(
                    tenantId, schedule.Id, occ.Id, $"PM:{schedule.Id}:{occ.OccurrenceKey}",
                    MaintenanceSystemActors.PreventiveMaintenanceWorkerId,
                    $"[PM] {schedule.Title}", schedule.Description,
                    schedule.WorkOrderCategory, schedule.WorkOrderPriority,
                    schedule.SiteId, schedule.BuildingId, schedule.FloorId, schedule.FacilityUnitId, schedule.AssetId,
                    occ.ScheduledDueAtUtc, occ.ScheduledDueAtUtc, assignedUserId, assignedTeamId, safety, snapshotJson, correlationId);

                var woRes = await _workOrderService.CreateFromMaintenanceScheduleAsync(cmd, ct);
                if (woRes.IsSuccess && woRes.Data is not null)
                {
                    occ.MarkGenerated(woRes.Data.Id, now);
                    generatedIds.Add(woRes.Data.Id);
                }
                else
                {
                    var errMsg = woRes.ErrorMessage ?? "Failed to generate runtime work order.";
                    occ.MarkFailed(errMsg, now);
                    schedule.RecordGenerationFailure(errMsg, now);
                    failed++;
                }

                await _dbContext.SaveChangesAsync(ct);
            }
        }

        return new ScheduleGenerationBatchResult(generatedIds.Count, skipped, failed, generatedIds);
    }

    private static string? CombineSafetyGuidelines(string? scheduleSafety, string? checklistSafety)
    {
        if (string.IsNullOrWhiteSpace(scheduleSafety)) return checklistSafety;
        if (string.IsNullOrWhiteSpace(checklistSafety)) return scheduleSafety;
        if (string.Equals(scheduleSafety.Trim(), checklistSafety.Trim(), StringComparison.Ordinal)) return scheduleSafety;
        return $"{scheduleSafety.Trim()}\n\nChecklist Safety:\n{checklistSafety.Trim()}";
    }
}

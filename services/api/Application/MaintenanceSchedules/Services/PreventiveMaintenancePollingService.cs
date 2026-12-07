namespace MaintenX.Api.Application.MaintenanceSchedules.Services;

using System.Data;
using MaintenX.Api.Application.Tenancy.Context;
using MaintenX.Api.Domain.MaintenanceSchedules;
using MaintenX.Api.Domain.Tenants;
using MaintenX.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

public sealed class PreventiveMaintenancePollingOptions
{
    public int PollIntervalSeconds { get; set; } = 30;
    public int BatchSize { get; set; } = 50;
    public int MaxFailureBackoffMinutes { get; set; } = 60;
    public int MaxLookaheadLeadTimeDays { get; set; } = 90;
}

public sealed record PollingCycleResult(
    int DiscoveredSchedules,
    int ProcessedSchedules,
    int GeneratedWorkOrders,
    int SkippedDueToLock,
    int FailedSchedules);

public interface IPreventiveMaintenancePollingDispatcher
{
    Task<PollingCycleResult> PollAndDispatchOnceAsync(CancellationToken ct = default);
}

public sealed class PreventiveMaintenancePollingDispatcher : IPreventiveMaintenancePollingDispatcher
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly PreventiveMaintenancePollingOptions _options;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<PreventiveMaintenancePollingDispatcher> _logger;

    public PreventiveMaintenancePollingDispatcher(
        IServiceScopeFactory scopeFactory,
        PreventiveMaintenancePollingOptions options,
        TimeProvider timeProvider,
        ILogger<PreventiveMaintenancePollingDispatcher> logger)
    {
        _scopeFactory = scopeFactory ?? throw new ArgumentNullException(nameof(scopeFactory));
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public async Task<PollingCycleResult> PollAndDispatchOnceAsync(CancellationToken ct = default)
    {
        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var candidates = await DiscoverDueCandidatesAsync(now, ct);

        var processed = 0;
        var generated = 0;
        var skippedLock = 0;
        var failed = 0;

        foreach (var (tenantId, scheduleId) in candidates)
        {
            if (ct.IsCancellationRequested) break;

            try
            {
                await using var scope = _scopeFactory.CreateAsyncScope();
                var accessor = (TenantContextAccessor)scope.ServiceProvider.GetRequiredService<ITenantContextAccessor>();
                accessor.SetContext(new TenantContext(
                    tenantId,
                    "pm-worker",
                    "Preventive Maintenance Worker",
                    MaintenanceSystemActors.PreventiveMaintenanceWorkerId,
                    Guid.Empty,
                    TenantMembershipRole.Owner,
                    TenantMembershipStatus.Active,
                    now));

                var db = scope.ServiceProvider.GetRequiredService<MaintenXDbContext>();
                var generator = scope.ServiceProvider.GetRequiredService<IMaintenanceWorkOrderGenerator>();

                var strategy = db.Database.CreateExecutionStrategy();
                var outcome = await strategy.ExecuteAsync(async () =>
                {
                    await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
                    var lockKey = ComputeScheduleLockKey(tenantId, scheduleId);
                    var acquired = await TryAcquireAdvisoryLockAsync(db, lockKey, ct);
                    if (!acquired)
                    {
                        await tx.RollbackAsync(ct);
                        return (Acquired: false, GeneratedCount: 0, FailedCount: 0);
                    }

                    var batch = await generator.ProcessScheduleAsync(tenantId, scheduleId, $"worker:{now:yyyyMMddHHmmss}", ct);
                    await tx.CommitAsync(ct);
                    return (Acquired: true, batch.GeneratedCount, batch.FailedCount);
                });

                if (!outcome.Acquired)
                {
                    skippedLock++;
                    continue;
                }

                processed++;
                generated += outcome.GeneratedCount;
                if (outcome.FailedCount > 0) failed++;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                failed++;
                _logger.LogError(ex, "Unhandled failure processing PM schedule {ScheduleId} for Tenant {TenantId}.", scheduleId, tenantId);
                await RecordUnhandledFailureAsync(tenantId, scheduleId, ex.Message, now, ct);
            }
        }

        return new PollingCycleResult(candidates.Count, processed, generated, skippedLock, failed);
    }

    private async Task<List<(Guid TenantId, Guid ScheduleId)>> DiscoverDueCandidatesAsync(DateTime now, CancellationToken ct)
    {
        await using var scope = _scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<MaintenXDbContext>();
        using var bypass = db.CreatePrivilegedTenantBypassScope("PM worker due-schedule discovery");

        var maxHorizon = now.AddDays(_options.MaxLookaheadLeadTimeDays);

        var calendarRows = await db.MaintenanceSchedules.AsNoTracking()
            .Where(s => s.Status == MaintenanceScheduleStatus.Active &&
                        s.RecurrenceType == MaintenanceRecurrenceType.Calendar &&
                        s.NextDueAtUtc != null &&
                        s.NextDueAtUtc <= maxHorizon)
            .OrderBy(s => s.NextDueAtUtc)
            .Take(_options.BatchSize * 2)
            .Select(s => new
            {
                s.TenantId,
                s.Id,
                s.LeadTimeDays,
                s.NextDueAtUtc,
                s.LastFailureAtUtc,
                s.ConsecutiveFailureCount
            })
            .ToListAsync(ct);

        var dueCalendar = calendarRows
            .Where(s => s.NextDueAtUtc!.Value <= now.AddDays(s.LeadTimeDays) && IsBackoffElapsed(s.LastFailureAtUtc, s.ConsecutiveFailureCount, now))
            .Select(s => (s.TenantId, s.Id))
            .Take(_options.BatchSize)
            .ToList();

        var remaining = Math.Max(0, _options.BatchSize - dueCalendar.Count);
        if (remaining == 0) return dueCalendar;

        var runtimePending = await (
            from occ in db.MaintenanceScheduleOccurrences.AsNoTracking()
            join sched in db.MaintenanceSchedules.AsNoTracking()
                on new { occ.TenantId, occ.ScheduleId } equals new { sched.TenantId, ScheduleId = sched.Id }
            where occ.Status == MaintenanceOccurrenceStatus.Pending &&
                  sched.Status == MaintenanceScheduleStatus.Active &&
                  sched.RecurrenceType == MaintenanceRecurrenceType.Runtime
            select new
            {
                sched.TenantId,
                sched.Id,
                sched.LastFailureAtUtc,
                sched.ConsecutiveFailureCount
            })
            .Distinct()
            .Take(remaining * 2)
            .ToListAsync(ct);

        foreach (var item in runtimePending)
        {
            if (dueCalendar.Count >= _options.BatchSize) break;
            if (!IsBackoffElapsed(item.LastFailureAtUtc, item.ConsecutiveFailureCount, now)) continue;
            var pair = (item.TenantId, item.Id);
            if (!dueCalendar.Contains(pair))
            {
                dueCalendar.Add(pair);
            }
        }

        return dueCalendar;
    }

    private bool IsBackoffElapsed(DateTime? lastFailureAtUtc, int consecutiveFailures, DateTime now)
    {
        if (!lastFailureAtUtc.HasValue || consecutiveFailures <= 0) return true;
        var exponent = Math.Min(consecutiveFailures - 1, 6);
        var delayMinutes = Math.Min(_options.MaxFailureBackoffMinutes, 1 << exponent);
        return now >= lastFailureAtUtc.Value.AddMinutes(delayMinutes);
    }

    private async Task RecordUnhandledFailureAsync(Guid tenantId, Guid scheduleId, string reason, DateTime now, CancellationToken ct)
    {
        try
        {
            await using var scope = _scopeFactory.CreateAsyncScope();
            var accessor = (TenantContextAccessor)scope.ServiceProvider.GetRequiredService<ITenantContextAccessor>();
            accessor.SetContext(new TenantContext(
                tenantId, "pm-worker", "Preventive Maintenance Worker",
                MaintenanceSystemActors.PreventiveMaintenanceWorkerId, Guid.Empty,
                TenantMembershipRole.Owner, TenantMembershipStatus.Active, now));

            var db = scope.ServiceProvider.GetRequiredService<MaintenXDbContext>();
            var sched = await db.MaintenanceSchedules.FirstOrDefaultAsync(s => s.TenantId == tenantId && s.Id == scheduleId, ct);
            if (sched is not null)
            {
                sched.RecordGenerationFailure(reason, now);
                await db.SaveChangesAsync(ct);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not persist failure state for PM schedule {ScheduleId}.", scheduleId);
        }
    }

    private static long ComputeScheduleLockKey(Guid tenantId, Guid scheduleId) =>
        BitConverter.ToInt64(tenantId.ToByteArray(), 0) ^
        BitConverter.ToInt64(scheduleId.ToByteArray(), 0) ^
        0x504D574F524B4552L;

    private static async Task<bool> TryAcquireAdvisoryLockAsync(MaintenXDbContext db, long lockKey, CancellationToken ct)
    {
        var conn = db.Database.GetDbConnection();
        if (conn.State != ConnectionState.Open)
        {
            await conn.OpenAsync(ct);
        }

        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT pg_try_advisory_xact_lock(@p0)";
        var param = cmd.CreateParameter();
        param.ParameterName = "@p0";
        param.Value = lockKey;
        cmd.Parameters.Add(param);

        var scalar = await cmd.ExecuteScalarAsync(ct);
        return scalar is bool b && b;
    }
}

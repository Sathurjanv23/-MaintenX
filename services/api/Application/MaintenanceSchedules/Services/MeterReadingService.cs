namespace MaintenX.Api.Application.MaintenanceSchedules.Services;

using System.Data;
using MaintenX.Api.Application.Authorization.Services;
using MaintenX.Api.Application.Facilities.Contracts;
using MaintenX.Api.Application.MaintenanceSchedules.Contracts;
using MaintenX.Api.Application.WorkOrders.Services;
using MaintenX.Api.Domain.Assets;
using MaintenX.Api.Domain.Authorization;
using MaintenX.Api.Domain.MaintenanceSchedules;
using MaintenX.Api.Domain.Tenants;
using MaintenX.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

public interface IMeterReadingService
{
    Task<MeterOperationResult<RecordMeterReadingResponse>> RecordMeterReadingAsync(
        Guid assetId,
        RecordMeterReadingRequest request,
        CancellationToken ct = default);

    Task<MeterOperationResult<PagedResult<EquipmentMeterReadingResponse>>> ListMeterReadingsAsync(
        Guid assetId,
        EquipmentMeterUnit? unit = null,
        int page = 1,
        int pageSize = 25,
        CancellationToken ct = default);
}

public sealed class MeterReadingService : IMeterReadingService
{
    private readonly MaintenXDbContext _dbContext;
    private readonly ITenantPermissionEvaluator _permissionEvaluator;
    private readonly ISiteAccessEvaluator _siteAccessEvaluator;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<MeterReadingService> _logger;

    public MeterReadingService(
        MaintenXDbContext dbContext,
        ITenantPermissionEvaluator permissionEvaluator,
        ISiteAccessEvaluator siteAccessEvaluator,
        TimeProvider timeProvider,
        ILogger<MeterReadingService> logger)
    {
        _dbContext = dbContext ?? throw new ArgumentNullException(nameof(dbContext));
        _permissionEvaluator = permissionEvaluator ?? throw new ArgumentNullException(nameof(permissionEvaluator));
        _siteAccessEvaluator = siteAccessEvaluator ?? throw new ArgumentNullException(nameof(siteAccessEvaluator));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public async Task<MeterOperationResult<RecordMeterReadingResponse>> RecordMeterReadingAsync(
        Guid assetId,
        RecordMeterReadingRequest request,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!Enum.IsDefined(request.Unit))
            return MeterOperationResult<RecordMeterReadingResponse>.Validation("Invalid equipment meter unit.");
        if (!Enum.IsDefined(request.ReadingKind))
            return MeterOperationResult<RecordMeterReadingResponse>.Validation("Invalid meter reading kind.");
        if (request.Value < 0m)
            return MeterOperationResult<RecordMeterReadingResponse>.Validation("Meter reading value cannot be negative.");

        var eval = await _permissionEvaluator.EvaluateAsync(PermissionCatalog.Tenant.MeterReadingsRecord, cancellationToken: ct);
        if (!eval.IsAllowed || !eval.TenantId.HasValue || !eval.UserId.HasValue || !eval.MembershipId.HasValue || !eval.TenantRole.HasValue)
        {
            return MeterOperationResult<RecordMeterReadingResponse>.Forbidden(
                eval.DenialReason ?? "You do not have permission to record equipment meter readings.");
        }

        var tenantId = eval.TenantId.Value;
        var actorUserId = eval.UserId.Value;
        var membershipId = eval.MembershipId.Value;
        var role = eval.TenantRole.Value;

        var strategy = _dbContext.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(async () =>
        {
            await using var tx = await _dbContext.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
            try
            {
                var lockKey = BitConverter.ToInt64(tenantId.ToByteArray(), 0) ^ BitConverter.ToInt64(assetId.ToByteArray(), 0) ^ 0x4D45544552L;
                await _dbContext.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock({lockKey});", ct);

                var asset = await _dbContext.Assets.AsNoTracking()
                    .FirstOrDefaultAsync(a => a.TenantId == tenantId && a.Id == assetId, ct);
                if (asset is null)
                {
                    await tx.RollbackAsync(ct);
                    return MeterOperationResult<RecordMeterReadingResponse>.NotFound("Asset was not found.");
                }

                if (!await _siteAccessEvaluator.HasSiteAccessAsync(tenantId, membershipId, role, asset.SiteId, ct))
                {
                    await tx.RollbackAsync(ct);
                    return MeterOperationResult<RecordMeterReadingResponse>.Forbidden(
                        "You do not have site access for this asset.", "SITE_ACCESS_DENIED");
                }

                if (asset.Status == AssetStatus.Archived)
                {
                    await tx.RollbackAsync(ct);
                    return MeterOperationResult<RecordMeterReadingResponse>.Conflict(
                        "Cannot record meter readings for an archived asset.", "ASSET_ARCHIVED");
                }

                var normalizedIdem = string.IsNullOrWhiteSpace(request.IdempotencyKey)
                    ? null
                    : request.IdempotencyKey.Trim();

                if (normalizedIdem is not null)
                {
                    var existing = await _dbContext.EquipmentMeterReadings.AsNoTracking()
                        .FirstOrDefaultAsync(r => r.TenantId == tenantId && r.AssetId == assetId && r.IdempotencyKey == normalizedIdem, ct);
                    if (existing is not null)
                    {
                        await tx.RollbackAsync(ct);
                        return MeterOperationResult<RecordMeterReadingResponse>.Ok(
                            new RecordMeterReadingResponse(MapReading(existing), Array.Empty<PendingRuntimeTrigger>()));
                    }
                }

                var latest = await _dbContext.EquipmentMeterReadings.AsNoTracking()
                    .Where(r => r.TenantId == tenantId && r.AssetId == assetId && r.Unit == request.Unit)
                    .OrderByDescending(r => r.Epoch)
                    .ThenByDescending(r => r.RecordedAtUtc)
                    .ThenByDescending(r => r.CreatedAtUtc)
                    .FirstOrDefaultAsync(ct);

                var currentEpoch = latest?.Epoch ?? 1;
                var currentCumulative = latest?.CumulativeTotal ?? 0m;
                var roundedValue = decimal.Round(request.Value, 4, MidpointRounding.AwayFromZero);

                int nextEpoch;
                decimal nextCumulative;
                switch (request.ReadingKind)
                {
                    case EquipmentMeterReadingKind.Cumulative:
                        if (roundedValue < currentCumulative)
                        {
                            await tx.RollbackAsync(ct);
                            return MeterOperationResult<RecordMeterReadingResponse>.Validation(
                                $"Cumulative reading {roundedValue} cannot be less than previous reading {currentCumulative}. Use Reset reading kind for meter replacement.",
                                "NON_MONOTONIC_READING");
                        }
                        nextEpoch = currentEpoch;
                        nextCumulative = roundedValue;
                        break;

                    case EquipmentMeterReadingKind.Incremental:
                        nextEpoch = currentEpoch;
                        nextCumulative = currentCumulative + roundedValue;
                        break;

                    case EquipmentMeterReadingKind.Reset:
                        nextEpoch = currentEpoch + 1;
                        nextCumulative = roundedValue;
                        break;

                    default:
                        await tx.RollbackAsync(ct);
                        return MeterOperationResult<RecordMeterReadingResponse>.Validation("Invalid meter reading kind.");
                }

                var now = _timeProvider.GetUtcNow().UtcDateTime;
                var recordedAt = request.RecordedAtUtc.HasValue
                    ? (request.RecordedAtUtc.Value.Kind == DateTimeKind.Utc
                        ? request.RecordedAtUtc.Value
                        : DateTime.SpecifyKind(request.RecordedAtUtc.Value.ToUniversalTime(), DateTimeKind.Utc))
                    : now;

                var reading = EquipmentMeterReading.Create(
                    tenantId, assetId, asset.SiteId, request.Unit, request.ReadingKind,
                    roundedValue, nextCumulative, nextEpoch, actorUserId, recordedAt, now,
                    normalizedIdem, request.Notes);

                _dbContext.EquipmentMeterReadings.Add(reading);

                var activeSchedules = await _dbContext.MaintenanceSchedules
                    .Where(s => s.TenantId == tenantId &&
                                s.AssetId == assetId &&
                                s.Status == MaintenanceScheduleStatus.Active &&
                                s.RecurrenceType == MaintenanceRecurrenceType.Runtime &&
                                s.RuntimeMeterUnit == request.Unit &&
                                (s.EndAtUtc == null || s.EndAtUtc >= recordedAt))
                    .ToListAsync(ct);

                var triggers = new List<PendingRuntimeTrigger>();
                foreach (var sched in activeSchedules)
                {
                    var rule = sched.RuntimeRule!;
                    if (request.ReadingKind == EquipmentMeterReadingKind.Reset)
                    {
                        sched.ResetRuntimeEpoch(nextEpoch, nextCumulative + rule.ThresholdInterval, now);
                        continue;
                    }

                    var threshold = sched.NextRuntimeThreshold ?? (rule.StartingBaselineReading + rule.ThresholdInterval);
                    var batchCount = 0;
                    var seq = sched.LastOccurrenceSequence;
                    while (threshold <= nextCumulative && batchCount < rule.MaxOccurrencesPerBatch)
                    {
                        seq++;
                        batchCount++;
                        var occKey = $"RUN:E{nextEpoch}:{threshold:F4}";
                        var occ = MaintenanceScheduleOccurrence.CreatePending(
                            tenantId, sched.Id, occKey, seq, recordedAt, threshold, now);
                        _dbContext.MaintenanceScheduleOccurrences.Add(occ);
                        triggers.Add(new PendingRuntimeTrigger(sched.Id, occ.Id, occKey, seq, threshold));

                        threshold += rule.ThresholdInterval;
                        sched.AdvanceRuntimeThreshold(threshold, nextEpoch, seq, now);
                    }
                }

                _dbContext.TenantAuditEvents.Add(TenantAuditEvent.Create(
                    tenantId, actorUserId, "EquipmentMeterReadingRecorded", "None", request.ReadingKind.ToString(),
                    $"Recorded {request.ReadingKind} {request.Unit} reading ({roundedValue} -> {nextCumulative}, epoch {nextEpoch}) on asset {assetId}; triggered {triggers.Count} schedule occurrence(s).",
                    now));

                await _dbContext.SaveChangesAsync(ct);
                await tx.CommitAsync(ct);

                return MeterOperationResult<RecordMeterReadingResponse>.Ok(
                    new RecordMeterReadingResponse(MapReading(reading), triggers));
            }
            catch (DbUpdateException ex)
            {
                await tx.RollbackAsync(ct);
                _logger.LogWarning(ex, "Database conflict while recording meter reading for Asset {AssetId}.", assetId);
                return MeterOperationResult<RecordMeterReadingResponse>.Conflict("Concurrent meter reading conflict.", "CONCURRENCY_CONFLICT");
            }
        });
    }

    public async Task<MeterOperationResult<PagedResult<EquipmentMeterReadingResponse>>> ListMeterReadingsAsync(
        Guid assetId,
        EquipmentMeterUnit? unit = null,
        int page = 1,
        int pageSize = 25,
        CancellationToken ct = default)
    {
        var eval = await _permissionEvaluator.EvaluateAsync(PermissionCatalog.Tenant.AssetsRead, cancellationToken: ct);
        if (!eval.IsAllowed || !eval.TenantId.HasValue || !eval.MembershipId.HasValue || !eval.TenantRole.HasValue)
        {
            return MeterOperationResult<PagedResult<EquipmentMeterReadingResponse>>.Forbidden(
                eval.DenialReason ?? "You do not have permission to view equipment meter readings.");
        }

        var tenantId = eval.TenantId.Value;
        var asset = await _dbContext.Assets.AsNoTracking()
            .Where(a => a.TenantId == tenantId && a.Id == assetId)
            .Select(a => new { a.Id, a.SiteId })
            .FirstOrDefaultAsync(ct);

        if (asset is null)
            return MeterOperationResult<PagedResult<EquipmentMeterReadingResponse>>.NotFound("Asset was not found.");

        if (!await _siteAccessEvaluator.HasSiteAccessAsync(tenantId, eval.MembershipId.Value, eval.TenantRole.Value, asset.SiteId, ct))
        {
            return MeterOperationResult<PagedResult<EquipmentMeterReadingResponse>>.Forbidden(
                "You do not have site access for this asset.", "SITE_ACCESS_DENIED");
        }

        var normPage = page < 1 ? 1 : page;
        var normSize = pageSize < 1 ? 25 : Math.Min(pageSize, 100);

        var q = _dbContext.EquipmentMeterReadings.AsNoTracking()
            .Where(r => r.TenantId == tenantId && r.AssetId == assetId);
        if (unit.HasValue) q = q.Where(r => r.Unit == unit.Value);

        var total = await q.CountAsync(ct);
        var items = await q
            .OrderByDescending(r => r.Epoch)
            .ThenByDescending(r => r.RecordedAtUtc)
            .ThenByDescending(r => r.CreatedAtUtc)
            .Skip((normPage - 1) * normSize)
            .Take(normSize)
            .ToListAsync(ct);

        return MeterOperationResult<PagedResult<EquipmentMeterReadingResponse>>.Ok(
            new PagedResult<EquipmentMeterReadingResponse>(items.Select(MapReading).ToList(), normPage, normSize, total));
    }

    private static EquipmentMeterReadingResponse MapReading(EquipmentMeterReading r) => new(
        r.Id, r.TenantId, r.AssetId, r.SiteId, r.Unit.ToString(), r.ReadingKind.ToString(),
        r.RawValue, r.CumulativeTotal, r.Epoch, r.IdempotencyKey, r.Notes,
        r.RecordedByUserId, r.RecordedAtUtc, r.CreatedAtUtc);
}

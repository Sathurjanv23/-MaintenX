namespace MaintenX.Api.Application.MaintenanceSchedules.Services;

using System.Data;
using System.Text.Json;
using MaintenX.Api.Application.Authorization.Services;
using MaintenX.Api.Application.Facilities.Contracts;
using MaintenX.Api.Application.MaintenanceSchedules.Contracts;
using MaintenX.Api.Domain.Authorization;
using MaintenX.Api.Domain.MaintenanceSchedules;
using MaintenX.Api.Domain.Tenants;
using MaintenX.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

public interface IMaintenanceChecklistService
{
    Task<MaintenanceOperationResult<PagedResult<MaintenanceChecklistResponse>>> ListChecklistsAsync(
        bool includeArchived = false,
        string? search = null,
        int page = 1,
        int pageSize = 25,
        CancellationToken ct = default);

    Task<MaintenanceOperationResult<MaintenanceChecklistResponse>> GetChecklistAsync(Guid checklistId, CancellationToken ct = default);
    Task<MaintenanceOperationResult<MaintenanceChecklistResponse>> CreateChecklistAsync(CreateMaintenanceChecklistRequest request, CancellationToken ct = default);
    Task<MaintenanceOperationResult<MaintenanceChecklistResponse>> UpdateChecklistAsync(Guid checklistId, UpdateMaintenanceChecklistRequest request, CancellationToken ct = default);
    Task<MaintenanceOperationResult<MaintenanceChecklistResponse>> ArchiveChecklistAsync(Guid checklistId, long expectedVersion, CancellationToken ct = default);
    Task<MaintenanceOperationResult<MaintenanceChecklistResponse>> RestoreChecklistAsync(Guid checklistId, long expectedVersion, CancellationToken ct = default);
}

public sealed class MaintenanceChecklistService : IMaintenanceChecklistService
{
    private readonly MaintenXDbContext _dbContext;
    private readonly ITenantPermissionEvaluator _permissionEvaluator;
    private readonly TimeProvider _timeProvider;

    public MaintenanceChecklistService(
        MaintenXDbContext dbContext,
        ITenantPermissionEvaluator permissionEvaluator,
        TimeProvider timeProvider)
    {
        _dbContext = dbContext ?? throw new ArgumentNullException(nameof(dbContext));
        _permissionEvaluator = permissionEvaluator ?? throw new ArgumentNullException(nameof(permissionEvaluator));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
    }

    public static string? BuildChecklistSnapshotJson(MaintenanceChecklist? checklist)
    {
        if (checklist is null) return null;
        var payload = new
        {
            checklistId = checklist.Id,
            checklistName = checklist.Name,
            checklistVersion = checklist.Version,
            safetyGuidelines = checklist.SafetyGuidelines,
            items = checklist.Items
                .OrderBy(i => i.SortOrder)
                .Select(i => new
                {
                    itemId = i.Id,
                    sortOrder = i.SortOrder,
                    title = i.Title,
                    instructions = i.Instructions,
                    isRequired = i.IsRequired
                })
                .ToArray()
        };
        return JsonSerializer.Serialize(payload);
    }

    public async Task<MaintenanceOperationResult<PagedResult<MaintenanceChecklistResponse>>> ListChecklistsAsync(
        bool includeArchived = false,
        string? search = null,
        int page = 1,
        int pageSize = 25,
        CancellationToken ct = default)
    {
        var eval = await _permissionEvaluator.EvaluateAsync(PermissionCatalog.Tenant.MaintenanceSchedulesRead, cancellationToken: ct);
        if (!eval.IsAllowed || !eval.TenantId.HasValue)
            return MaintenanceOperationResult<PagedResult<MaintenanceChecklistResponse>>.Forbidden(eval.DenialReason ?? "Forbidden");

        var normPage = page < 1 ? 1 : page;
        var normSize = pageSize < 1 ? 25 : Math.Min(pageSize, 100);

        var q = _dbContext.MaintenanceChecklists.AsNoTracking()
            .Include(c => c.Items)
            .Where(c => c.TenantId == eval.TenantId.Value);

        if (!includeArchived) q = q.Where(c => !c.IsArchived);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim().ToLowerInvariant();
            q = q.Where(c => c.Name.ToLower().Contains(term));
        }

        var total = await q.CountAsync(ct);
        var items = await q.OrderBy(c => c.Name).ThenBy(c => c.Id)
            .Skip((normPage - 1) * normSize)
            .Take(normSize)
            .ToListAsync(ct);

        return MaintenanceOperationResult<PagedResult<MaintenanceChecklistResponse>>.Ok(
            new PagedResult<MaintenanceChecklistResponse>(items.Select(MapChecklist).ToList(), normPage, normSize, total));
    }

    public async Task<MaintenanceOperationResult<MaintenanceChecklistResponse>> GetChecklistAsync(Guid checklistId, CancellationToken ct = default)
    {
        var eval = await _permissionEvaluator.EvaluateAsync(PermissionCatalog.Tenant.MaintenanceSchedulesRead, cancellationToken: ct);
        if (!eval.IsAllowed || !eval.TenantId.HasValue)
            return MaintenanceOperationResult<MaintenanceChecklistResponse>.Forbidden(eval.DenialReason ?? "Forbidden");

        var checklist = await _dbContext.MaintenanceChecklists.AsNoTracking()
            .Include(c => c.Items)
            .FirstOrDefaultAsync(c => c.TenantId == eval.TenantId.Value && c.Id == checklistId, ct);

        return checklist is null
            ? MaintenanceOperationResult<MaintenanceChecklistResponse>.NotFound("Checklist was not found.")
            : MaintenanceOperationResult<MaintenanceChecklistResponse>.Ok(MapChecklist(checklist));
    }

    public async Task<MaintenanceOperationResult<MaintenanceChecklistResponse>> CreateChecklistAsync(
        CreateMaintenanceChecklistRequest request,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var eval = await _permissionEvaluator.EvaluateAsync(PermissionCatalog.Tenant.MaintenanceSchedulesManage, cancellationToken: ct);
        if (!eval.IsAllowed || !eval.TenantId.HasValue || !eval.UserId.HasValue)
            return MaintenanceOperationResult<MaintenanceChecklistResponse>.Forbidden(eval.DenialReason ?? "Forbidden");

        var now = _timeProvider.GetUtcNow().UtcDateTime;
        MaintenanceChecklist checklist;
        try
        {
            checklist = MaintenanceChecklist.Create(
                eval.TenantId.Value,
                request.Name,
                request.Description,
                request.SafetyGuidelines,
                request.Items?.Select(i => (i.Title, i.Instructions, i.IsRequired)),
                now);
        }
        catch (Exception ex) when (ex is ArgumentException or ArgumentOutOfRangeException)
        {
            return MaintenanceOperationResult<MaintenanceChecklistResponse>.Validation(ex.Message);
        }

        _dbContext.MaintenanceChecklists.Add(checklist);
        _dbContext.TenantAuditEvents.Add(TenantAuditEvent.Create(
            eval.TenantId.Value, eval.UserId.Value, "MaintenanceChecklistCreated", "None", "Active",
            $"Created checklist {checklist.Id} ({checklist.Name})", now));
        await _dbContext.SaveChangesAsync(ct);

        return MaintenanceOperationResult<MaintenanceChecklistResponse>.Ok(MapChecklist(checklist));
    }

    public async Task<MaintenanceOperationResult<MaintenanceChecklistResponse>> UpdateChecklistAsync(
        Guid checklistId,
        UpdateMaintenanceChecklistRequest request,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var eval = await _permissionEvaluator.EvaluateAsync(PermissionCatalog.Tenant.MaintenanceSchedulesManage, cancellationToken: ct);
        if (!eval.IsAllowed || !eval.TenantId.HasValue || !eval.UserId.HasValue)
            return MaintenanceOperationResult<MaintenanceChecklistResponse>.Forbidden(eval.DenialReason ?? "Forbidden");

        var strategy = _dbContext.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(async () =>
        {
            await using var tx = await _dbContext.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
            var checklist = await _dbContext.MaintenanceChecklists
                .Include(c => c.Items)
                .FirstOrDefaultAsync(c => c.TenantId == eval.TenantId.Value && c.Id == checklistId, ct);

            if (checklist is null)
            {
                await tx.RollbackAsync(ct);
                return MaintenanceOperationResult<MaintenanceChecklistResponse>.NotFound("Checklist was not found.");
            }

            if (checklist.Version != request.ExpectedVersion)
            {
                await tx.RollbackAsync(ct);
                return MaintenanceOperationResult<MaintenanceChecklistResponse>.Conflict("Checklist was modified concurrently.", "CONCURRENCY_CONFLICT");
            }

            var now = _timeProvider.GetUtcNow().UtcDateTime;
            try
            {
                checklist.Update(
                    request.Name,
                    request.Description,
                    request.SafetyGuidelines,
                    request.Items?.Select(i => (i.Title, i.Instructions, i.IsRequired)),
                    now);
            }
            catch (ArgumentException ex)
            {
                await tx.RollbackAsync(ct);
                return MaintenanceOperationResult<MaintenanceChecklistResponse>.Validation(ex.Message);
            }
            catch (InvalidOperationException ex)
            {
                await tx.RollbackAsync(ct);
                return MaintenanceOperationResult<MaintenanceChecklistResponse>.Conflict(ex.Message, "INVALID_STATE");
            }

            _dbContext.TenantAuditEvents.Add(TenantAuditEvent.Create(
                eval.TenantId.Value, eval.UserId.Value, "MaintenanceChecklistUpdated", "Active", "Active",
                $"Updated checklist {checklist.Id} ({checklist.Name}) v{checklist.Version}", now));

            await _dbContext.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return MaintenanceOperationResult<MaintenanceChecklistResponse>.Ok(MapChecklist(checklist));
        });
    }

    public async Task<MaintenanceOperationResult<MaintenanceChecklistResponse>> ArchiveChecklistAsync(
        Guid checklistId,
        long expectedVersion,
        CancellationToken ct = default)
    {
        var eval = await _permissionEvaluator.EvaluateAsync(PermissionCatalog.Tenant.MaintenanceSchedulesManage, cancellationToken: ct);
        if (!eval.IsAllowed || !eval.TenantId.HasValue || !eval.UserId.HasValue)
            return MaintenanceOperationResult<MaintenanceChecklistResponse>.Forbidden(eval.DenialReason ?? "Forbidden");

        var checklist = await _dbContext.MaintenanceChecklists.Include(c => c.Items)
            .FirstOrDefaultAsync(c => c.TenantId == eval.TenantId.Value && c.Id == checklistId, ct);
        if (checklist is null) return MaintenanceOperationResult<MaintenanceChecklistResponse>.NotFound("Checklist was not found.");
        if (checklist.Version != expectedVersion)
            return MaintenanceOperationResult<MaintenanceChecklistResponse>.Conflict("Checklist was modified concurrently.", "CONCURRENCY_CONFLICT");

        var now = _timeProvider.GetUtcNow().UtcDateTime;
        if (checklist.Archive(now))
        {
            _dbContext.TenantAuditEvents.Add(TenantAuditEvent.Create(
                eval.TenantId.Value, eval.UserId.Value, "MaintenanceChecklistArchived", "Active", "Archived",
                $"Archived checklist {checklist.Id} ({checklist.Name})", now));
            await _dbContext.SaveChangesAsync(ct);
        }

        return MaintenanceOperationResult<MaintenanceChecklistResponse>.Ok(MapChecklist(checklist));
    }

    public async Task<MaintenanceOperationResult<MaintenanceChecklistResponse>> RestoreChecklistAsync(
        Guid checklistId,
        long expectedVersion,
        CancellationToken ct = default)
    {
        var eval = await _permissionEvaluator.EvaluateAsync(PermissionCatalog.Tenant.MaintenanceSchedulesManage, cancellationToken: ct);
        if (!eval.IsAllowed || !eval.TenantId.HasValue || !eval.UserId.HasValue)
            return MaintenanceOperationResult<MaintenanceChecklistResponse>.Forbidden(eval.DenialReason ?? "Forbidden");

        var checklist = await _dbContext.MaintenanceChecklists.Include(c => c.Items)
            .FirstOrDefaultAsync(c => c.TenantId == eval.TenantId.Value && c.Id == checklistId, ct);
        if (checklist is null) return MaintenanceOperationResult<MaintenanceChecklistResponse>.NotFound("Checklist was not found.");
        if (checklist.Version != expectedVersion)
            return MaintenanceOperationResult<MaintenanceChecklistResponse>.Conflict("Checklist was modified concurrently.", "CONCURRENCY_CONFLICT");

        var now = _timeProvider.GetUtcNow().UtcDateTime;
        if (checklist.Restore(now))
        {
            _dbContext.TenantAuditEvents.Add(TenantAuditEvent.Create(
                eval.TenantId.Value, eval.UserId.Value, "MaintenanceChecklistRestored", "Archived", "Active",
                $"Restored checklist {checklist.Id} ({checklist.Name})", now));
            await _dbContext.SaveChangesAsync(ct);
        }

        return MaintenanceOperationResult<MaintenanceChecklistResponse>.Ok(MapChecklist(checklist));
    }

    private static MaintenanceChecklistResponse MapChecklist(MaintenanceChecklist c) => new(
        c.Id, c.TenantId, c.Name, c.Description, c.SafetyGuidelines, c.IsArchived, c.ArchivedAtUtc,
        c.CreatedAtUtc, c.UpdatedAtUtc, c.Version,
        c.Items.OrderBy(i => i.SortOrder)
            .Select(i => new MaintenanceChecklistItemResponse(i.Id, i.SortOrder, i.Title, i.Instructions, i.IsRequired))
            .ToList());
}

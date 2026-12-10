namespace MaintenX.Api.Application.WorkOrders.Services;

using System.Data;
using System.Text.Json;
using MaintenX.Api.Application.Authorization.Services;
using MaintenX.Api.Application.WorkOrders.Contracts;
using MaintenX.Api.Domain.Authorization;
using MaintenX.Api.Domain.WorkOrders;
using MaintenX.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

public interface IMobileSyncService
{
    Task<WorkOrderOperationResult<MobileSyncBatchResponse>> ProcessBatchAsync(
        MobileSyncBatchRequest request,
        string? correlationId = null,
        CancellationToken ct = default);
}

public sealed class MobileSyncService : IMobileSyncService
{
    private const int MaxBatchSize = 20;

    private readonly MaintenXDbContext _dbContext;
    private readonly ITenantPermissionEvaluator _permissionEvaluator;
    private readonly IWorkOrderService _workOrderService;
    private readonly IWorkOrderSignOffService? _signOffService;
    private readonly TimeProvider _timeProvider;

    public MobileSyncService(
        MaintenXDbContext dbContext,
        ITenantPermissionEvaluator permissionEvaluator,
        IWorkOrderService workOrderService,
        TimeProvider timeProvider,
        IWorkOrderSignOffService? signOffService = null)
    {
        _dbContext = dbContext ?? throw new ArgumentNullException(nameof(dbContext));
        _permissionEvaluator = permissionEvaluator ?? throw new ArgumentNullException(nameof(permissionEvaluator));
        _workOrderService = workOrderService ?? throw new ArgumentNullException(nameof(workOrderService));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
        _signOffService = signOffService;
    }

    public async Task<WorkOrderOperationResult<MobileSyncBatchResponse>> ProcessBatchAsync(
        MobileSyncBatchRequest request,
        string? correlationId = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.Operations is null || request.Operations.Count == 0)
            return WorkOrderOperationResult<MobileSyncBatchResponse>.Validation("At least one sync operation is required.");
        if (request.Operations.Count > MaxBatchSize)
            return WorkOrderOperationResult<MobileSyncBatchResponse>.Validation($"Batch size cannot exceed {MaxBatchSize} operations.");

        var eval = await _permissionEvaluator.EvaluateAsync(PermissionCatalog.Tenant.WorkOrdersComplete, cancellationToken: ct);
        if (!eval.IsAllowed || !eval.TenantId.HasValue || !eval.UserId.HasValue)
            return WorkOrderOperationResult<MobileSyncBatchResponse>.Forbidden(eval.DenialReason ?? "Forbidden");

        var tenantId = eval.TenantId.Value;
        var actorUserId = eval.UserId.Value;
        var outcomes = new List<MobileSyncOperationOutcome>(request.Operations.Count);

        foreach (var op in request.Operations)
        {
            outcomes.Add(await ProcessSingleOperationAsync(tenantId, actorUserId, op, correlationId, ct));
        }

        return WorkOrderOperationResult<MobileSyncBatchResponse>.Ok(
            new MobileSyncBatchResponse(_timeProvider.GetUtcNow().UtcDateTime, outcomes));
    }

    private async Task<MobileSyncOperationOutcome> ProcessSingleOperationAsync(
        Guid tenantId,
        Guid actorUserId,
        MobileSyncOperationRequest op,
        string? correlationId,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(op.IdempotencyKey) || op.WorkOrderId == Guid.Empty)
        {
            return new MobileSyncOperationOutcome(
                op.IdempotencyKey ?? string.Empty, op.WorkOrderId, op.OperationType.ToString(),
                "Rejected", false, 400, null, null, null, "VALIDATION_ERROR", "IdempotencyKey and WorkOrderId are required.");
        }

        var normalizedKey = op.IdempotencyKey.Trim();
        var canonicalPayload = JsonSerializer.Serialize(new
        {
            op.WorkOrderId,
            OperationType = op.OperationType.ToString(),
            op.ExpectedVersion,
            Payload = op.Payload.ValueKind == JsonValueKind.Undefined ? "{}" : op.Payload.GetRawText()
        });
        var payloadHash = MobileSyncOperationReceipt.ComputePayloadHash(canonicalPayload);

        var existingReceipt = await _dbContext.MobileSyncOperationReceipts.AsNoTracking()
            .FirstOrDefaultAsync(r => r.TenantId == tenantId &&
                                      r.ActorUserId == actorUserId &&
                                      r.IdempotencyKey == normalizedKey, ct);

        if (existingReceipt is not null)
        {
            if (!string.Equals(existingReceipt.PayloadHash, payloadHash, StringComparison.Ordinal))
            {
                return new MobileSyncOperationOutcome(
                    normalizedKey, op.WorkOrderId, op.OperationType.ToString(),
                    "Conflict", false, 409, null, null, null, "IDEMPOTENCY_PAYLOAD_CONFLICT",
                    "IdempotencyKey was already used with a different operation payload.");
            }

            return new MobileSyncOperationOutcome(
                normalizedKey, existingReceipt.WorkOrderId, existingReceipt.OperationType,
                "Acknowledged", true, existingReceipt.HttpStatusCode, existingReceipt.ResultingVersion,
                existingReceipt.ResultingVersion, null, null, null);
        }

        var strategy = _dbContext.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(async () =>
        {
            await using var tx = await _dbContext.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
            var (success, statusCode, resultingVersion, responseJson, errorCode, errorMessage) =
                await DispatchOperationAsync(op, correlationId, ct);

            if (!success)
            {
                await tx.RollbackAsync(ct);
                var currentState = await _dbContext.WorkOrders.AsNoTracking()
                    .Where(w => w.TenantId == tenantId && w.Id == op.WorkOrderId)
                    .Select(w => new { w.Version, Status = w.Status.ToString() })
                    .FirstOrDefaultAsync(ct);

                var statusLabel = statusCode == 409 ? "Conflict" : "Rejected";
                return new MobileSyncOperationOutcome(
                    normalizedKey, op.WorkOrderId, op.OperationType.ToString(),
                    statusLabel, false, statusCode, null,
                    currentState?.Version, currentState?.Status, errorCode, errorMessage);
            }

            var receipt = MobileSyncOperationReceipt.Create(
                tenantId,
                actorUserId,
                op.WorkOrderId,
                normalizedKey,
                op.OperationType.ToString(),
                payloadHash,
                statusCode,
                responseJson,
                resultingVersion,
                _timeProvider.GetUtcNow().UtcDateTime);

            _dbContext.MobileSyncOperationReceipts.Add(receipt);
            await _dbContext.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);

            return new MobileSyncOperationOutcome(
                normalizedKey, op.WorkOrderId, op.OperationType.ToString(),
                "Acknowledged", false, statusCode, resultingVersion,
                resultingVersion, null, null, null);
        });
    }

    private async Task<(bool Success, int StatusCode, long? ResultingVersion, string ResponseJson, string? ErrorCode, string? ErrorMessage)>
        DispatchOperationAsync(MobileSyncOperationRequest op, string? correlationId, CancellationToken ct)
    {
        switch (op.OperationType)
        {
            case MobileSyncOperationType.AcknowledgeSafety:
            {
                var req = JsonSerializer.Deserialize<AcknowledgeWorkOrderSafetyRequest>(
                    op.Payload.GetRawText(), JsonOpts) ?? new AcknowledgeWorkOrderSafetyRequest(true);
                var res = await _workOrderService.AcknowledgeSafetyAsync(op.WorkOrderId, req, correlationId, ct);
                return MapServiceResult(res, _ => (long?)op.ExpectedVersion);
            }
            case MobileSyncOperationType.StartWork:
            {
                var res = await _workOrderService.StartWorkAsync(
                    op.WorkOrderId, new WorkOrderActionVersionRequest(op.ExpectedVersion), correlationId, ct);
                return MapServiceResult(res, d => d.Version);
            }
            case MobileSyncOperationType.PutOnHold:
            {
                var reason = op.Payload.TryGetProperty("reason", out var rEl) ? rEl.GetString() ?? "On hold" : "On hold";
                var res = await _workOrderService.PutOnHoldAsync(
                    op.WorkOrderId, new WorkOrderReasonRequest(op.ExpectedVersion, reason), correlationId, ct);
                return MapServiceResult(res, d => d.Version);
            }
            case MobileSyncOperationType.ResumeWork:
            {
                var res = await _workOrderService.ResumeWorkAsync(
                    op.WorkOrderId, new WorkOrderActionVersionRequest(op.ExpectedVersion), correlationId, ct);
                return MapServiceResult(res, d => d.Version);
            }
            case MobileSyncOperationType.UpsertChecklistItem:
            {
                var req = JsonSerializer.Deserialize<UpdateWorkOrderChecklistItemRequest>(
                    op.Payload.GetRawText(), JsonOpts);
                if (req is null) return (false, 400, null, "{}", "VALIDATION_ERROR", "Checklist payload is required.");
                var res = await _workOrderService.UpsertWorkOrderChecklistItemAsync(op.WorkOrderId, req, correlationId, ct);
                return MapServiceResult(res, d => d.Version);
            }
            case MobileSyncOperationType.SubmitResolution:
            {
                var req = JsonSerializer.Deserialize<SubmitWorkOrderResolutionRequest>(
                    op.Payload.GetRawText(), JsonOpts);
                if (req is null) return (false, 400, null, "{}", "VALIDATION_ERROR", "Resolution payload is required.");
                var normalized = req with { ExpectedVersion = op.ExpectedVersion };
                var res = await _workOrderService.SubmitResolutionAsync(op.WorkOrderId, normalized, correlationId, ct);
                return MapServiceResult(res, d => d.Version);
            }
            case MobileSyncOperationType.SubmitSignOff:
            {
                if (_signOffService is null)
                    return (false, 500, null, "{}", "SIGN_OFF_SERVICE_UNAVAILABLE", "Sign-off service is not configured.");
                var req = JsonSerializer.Deserialize<SubmitWorkOrderSignOffRequest>(
                    op.Payload.GetRawText(), JsonOpts);
                if (req is null) return (false, 400, null, "{}", "VALIDATION_ERROR", "Sign-off payload is required.");
                var res = await _signOffService.SubmitSignOffAsync(op.WorkOrderId, req, ct);
                return MapServiceResult(res, _ => (long?)op.ExpectedVersion);
            }
            default:
                return (false, 400, null, "{}", "UNSUPPORTED_OPERATION", "Unsupported sync operation type.");
        }
    }

    private static readonly JsonSerializerOptions JsonOpts = new() { PropertyNameCaseInsensitive = true };

    private static (bool Success, int StatusCode, long? ResultingVersion, string ResponseJson, string? ErrorCode, string? ErrorMessage)
        MapServiceResult<T>(WorkOrderOperationResult<T> result, Func<T, long?> versionSelector)
    {
        if (result.IsSuccess && result.Data is not null)
        {
            return (true, 200, versionSelector(result.Data), JsonSerializer.Serialize(result.Data), null, null);
        }
        return (false, (int)result.ErrorKind, null, "{}", result.ErrorCode, result.ErrorMessage);
    }
}

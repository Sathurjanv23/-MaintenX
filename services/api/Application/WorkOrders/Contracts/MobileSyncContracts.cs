namespace MaintenX.Api.Application.WorkOrders.Contracts;

using System.Text.Json;

public enum MobileSyncOperationType
{
    AcknowledgeSafety = 1,
    StartWork = 2,
    PutOnHold = 3,
    ResumeWork = 4,
    UpsertChecklistItem = 5,
    SubmitResolution = 6,
    SubmitSignOff = 7
}

public sealed record MobileSyncOperationRequest(
    string IdempotencyKey,
    Guid WorkOrderId,
    MobileSyncOperationType OperationType,
    long ExpectedVersion,
    JsonElement Payload);

public sealed record MobileSyncBatchRequest(
    IReadOnlyList<MobileSyncOperationRequest> Operations);

public sealed record MobileSyncOperationOutcome(
    string IdempotencyKey,
    Guid WorkOrderId,
    string OperationType,
    string Status,
    bool Replayed,
    int HttpStatusCode,
    long? ResultingVersion,
    long? CurrentServerVersion,
    string? CurrentServerStatus,
    string? ErrorCode,
    string? ErrorMessage);

public sealed record MobileSyncBatchResponse(
    DateTime ServerTimestampUtc,
    IReadOnlyList<MobileSyncOperationOutcome> Outcomes);

namespace MaintenX.Api.Application.MaintenanceSchedules.Contracts;

using MaintenX.Api.Domain.MaintenanceSchedules;

public sealed record RecordMeterReadingRequest(
    EquipmentMeterUnit Unit,
    EquipmentMeterReadingKind ReadingKind,
    decimal Value,
    DateTime? RecordedAtUtc = null,
    string? IdempotencyKey = null,
    string? Notes = null);

public sealed record EquipmentMeterReadingResponse(
    Guid Id,
    Guid TenantId,
    Guid AssetId,
    Guid SiteId,
    string Unit,
    string ReadingKind,
    decimal RawValue,
    decimal CumulativeTotal,
    int Epoch,
    string? IdempotencyKey,
    string? Notes,
    Guid RecordedByUserId,
    DateTime RecordedAtUtc,
    DateTime CreatedAtUtc);

public sealed record PendingRuntimeTrigger(
    Guid ScheduleId,
    Guid OccurrenceId,
    string OccurrenceKey,
    long SequenceNumber,
    decimal ThresholdValue);

public sealed record RecordMeterReadingResponse(
    EquipmentMeterReadingResponse Reading,
    IReadOnlyList<PendingRuntimeTrigger> TriggeredOccurrences);

public enum MeterOperationErrorKind
{
    None = 0,
    Validation = 1,
    NotFound = 2,
    Forbidden = 3,
    Conflict = 4
}

public sealed record MeterOperationResult<T>(
    bool IsSuccess,
    T? Data,
    MeterOperationErrorKind ErrorKind,
    string? ErrorCode,
    string? ErrorMessage)
{
    public static MeterOperationResult<T> Ok(T data) => new(true, data, MeterOperationErrorKind.None, null, null);
    public static MeterOperationResult<T> Validation(string message, string code = "VALIDATION_ERROR") => new(false, default, MeterOperationErrorKind.Validation, code, message);
    public static MeterOperationResult<T> NotFound(string message, string code = "NOT_FOUND") => new(false, default, MeterOperationErrorKind.NotFound, code, message);
    public static MeterOperationResult<T> Forbidden(string message, string code = "FORBIDDEN") => new(false, default, MeterOperationErrorKind.Forbidden, code, message);
    public static MeterOperationResult<T> Conflict(string message, string code = "CONFLICT") => new(false, default, MeterOperationErrorKind.Conflict, code, message);
}

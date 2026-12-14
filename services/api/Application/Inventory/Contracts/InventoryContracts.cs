namespace MaintenX.Api.Application.Inventory.Contracts;

using MaintenX.Api.Domain.Inventory;

public enum InventoryOperationErrorKind
{
    None = 0,
    Validation = 400,
    Unauthorized = 401,
    Forbidden = 403,
    NotFound = 404,
    Conflict = 409
}

public sealed record InventoryOperationResult<T>
{
    public bool IsSuccess { get; private init; }
    public T? Data { get; private init; }
    public InventoryOperationErrorKind ErrorKind { get; private init; }
    public string? ErrorCode { get; private init; }
    public string? ErrorMessage { get; private init; }

    public static InventoryOperationResult<T> Success(T data) => new()
    {
        IsSuccess = true,
        Data = data
    };

    public static InventoryOperationResult<T> Fail(
        InventoryOperationErrorKind kind,
        string code,
        string message) => new()
    {
        IsSuccess = false,
        ErrorKind = kind,
        ErrorCode = code,
        ErrorMessage = message
    };
}

public sealed record SparePartDto(
    Guid Id,
    string Sku,
    string Name,
    string? Description,
    string UnitOfMeasure,
    decimal UnitCost,
    decimal ReorderPoint,
    SparePartStatus Status,
    DateTime CreatedAtUtc,
    DateTime UpdatedAtUtc,
    long Version);

public sealed record CreateSparePartRequest(
    string Sku,
    string Name,
    string? Description,
    string UnitOfMeasure,
    decimal UnitCost,
    decimal ReorderPoint);

public sealed record InventoryStoreDto(
    Guid Id,
    Guid SiteId,
    string SiteCode,
    string SiteName,
    string Code,
    string Name,
    string? Description,
    InventoryStoreStatus Status,
    DateTime CreatedAtUtc,
    long Version);

public sealed record CreateInventoryStoreRequest(
    Guid SiteId,
    string Code,
    string Name,
    string? Description);

public sealed record InventoryBalanceDto(
    Guid Id,
    Guid StoreId,
    string StoreCode,
    Guid SiteId,
    Guid PartId,
    string Sku,
    string PartName,
    string UnitOfMeasure,
    decimal UnitCost,
    decimal OnHandQuantity,
    decimal ReservedQuantity,
    decimal AvailableQuantity,
    decimal ReorderPoint,
    DateTime UpdatedAtUtc,
    long Version);

public sealed record InventoryMovementDto(
    Guid Id,
    Guid StoreId,
    string StoreCode,
    Guid PartId,
    string Sku,
    InventoryMovementType MovementType,
    decimal Quantity,
    decimal UnitCostSnapshot,
    decimal TotalCostSnapshot,
    decimal BalanceAfterOnHand,
    string IdempotencyKey,
    Guid? WorkOrderId,
    Guid? TransferPairId,
    string? Notes,
    Guid ActorUserId,
    DateTime CreatedAtUtc);

public sealed record ReceiveStockRequest(
    Guid StoreId,
    Guid PartId,
    decimal Quantity,
    decimal? UnitCostOverride,
    string IdempotencyKey,
    string? Notes);

public sealed record AdjustStockRequest(
    Guid StoreId,
    Guid PartId,
    decimal QuantityDelta,
    string IdempotencyKey,
    string Reason);

public sealed record TransferStockRequest(
    Guid SourceStoreId,
    Guid DestinationStoreId,
    Guid PartId,
    decimal Quantity,
    string IdempotencyKey,
    string? Notes);

public sealed record TransferStockResponse(
    Guid TransferPairId,
    InventoryMovementDto OutMovement,
    InventoryMovementDto InMovement);

public sealed record ReserveWorkOrderPartRequest(
    Guid StoreId,
    Guid PartId,
    decimal Quantity);

public sealed record ConsumeWorkOrderPartRequest(
    decimal Quantity,
    string IdempotencyKey,
    string? Notes);

public sealed record WorkOrderPartReservationDto(
    Guid Id,
    Guid WorkOrderId,
    Guid StoreId,
    string StoreCode,
    Guid PartId,
    string Sku,
    string PartName,
    decimal ReservedQuantity,
    decimal ConsumedQuantity,
    decimal RemainingQuantity,
    decimal UnitCostSnapshot,
    WorkOrderPartReservationStatus Status,
    DateTime CreatedAtUtc,
    DateTime UpdatedAtUtc,
    long Version);

public sealed record PagedInventoryResponse<T>(
    IReadOnlyList<T> Items,
    int TotalCount,
    int Page,
    int PageSize);

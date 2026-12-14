namespace MaintenX.Api.Domain.Inventory;

public enum SparePartStatus
{
    Active = 1,
    Archived = 2
}

public enum InventoryStoreStatus
{
    Active = 1,
    Archived = 2
}

public enum InventoryMovementType
{
    Receipt = 1,
    Issue = 2,
    TransferOut = 3,
    TransferIn = 4,
    AdjustmentIncrease = 5,
    AdjustmentDecrease = 6,
    Reversal = 7
}

public enum WorkOrderPartReservationStatus
{
    Active = 1,
    PartiallyConsumed = 2,
    Consumed = 3,
    Released = 4
}

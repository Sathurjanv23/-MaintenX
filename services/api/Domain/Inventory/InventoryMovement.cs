namespace MaintenX.Api.Domain.Inventory;

using MaintenX.Api.Domain.Tenants;

public sealed class InventoryMovement : ITenantEntity
{
    public const int MaxIdempotencyKeyLength = 128;
    public const int MaxNotesLength = 500;

    private InventoryMovement()
    {
    }

    public Guid Id { get; private set; }
    public Guid TenantId { get; private set; }
    public Guid StoreId { get; private set; }
    public Guid PartId { get; private set; }
    public InventoryMovementType MovementType { get; private set; }
    public decimal Quantity { get; private set; }
    public decimal UnitCostSnapshot { get; private set; }
    public decimal TotalCostSnapshot { get; private set; }
    public decimal BalanceAfterOnHand { get; private set; }
    public string IdempotencyKey { get; private set; } = string.Empty;
    public Guid? WorkOrderId { get; private set; }
    public Guid? TransferPairId { get; private set; }
    public Guid? ReversedMovementId { get; private set; }
    public string? Notes { get; private set; }
    public Guid ActorUserId { get; private set; }
    public DateTime CreatedAtUtc { get; private set; }

    public static InventoryMovement Create(
        Guid tenantId,
        Guid storeId,
        Guid partId,
        InventoryMovementType movementType,
        decimal quantity,
        decimal unitCostSnapshot,
        decimal balanceAfterOnHand,
        string idempotencyKey,
        Guid actorUserId,
        DateTime utcNow,
        Guid? workOrderId = null,
        Guid? transferPairId = null,
        Guid? reversedMovementId = null,
        string? notes = null)
    {
        if (tenantId == Guid.Empty) throw new ArgumentException("TenantId is required.", nameof(tenantId));
        if (storeId == Guid.Empty) throw new ArgumentException("StoreId is required.", nameof(storeId));
        if (partId == Guid.Empty) throw new ArgumentException("PartId is required.", nameof(partId));
        if (actorUserId == Guid.Empty) throw new ArgumentException("ActorUserId is required.", nameof(actorUserId));
        if (string.IsNullOrWhiteSpace(idempotencyKey)) throw new ArgumentException("IdempotencyKey is required.", nameof(idempotencyKey));
        var roundedQty = decimal.Round(quantity, 4, MidpointRounding.AwayFromZero);
        if (roundedQty <= 0m) throw new ArgumentOutOfRangeException(nameof(quantity), "Quantity must be positive.");
        if (unitCostSnapshot < 0m) throw new ArgumentOutOfRangeException(nameof(unitCostSnapshot), "UnitCostSnapshot cannot be negative.");
        if (balanceAfterOnHand < 0m) throw new ArgumentOutOfRangeException(nameof(balanceAfterOnHand), "BalanceAfterOnHand cannot be negative.");

        var trimmedKey = idempotencyKey.Trim();
        if (trimmedKey.Length > MaxIdempotencyKeyLength)
        {
            throw new ArgumentException($"IdempotencyKey cannot exceed {MaxIdempotencyKeyLength} characters.", nameof(idempotencyKey));
        }

        var trimmedNotes = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim();
        if (trimmedNotes?.Length > MaxNotesLength) trimmedNotes = trimmedNotes[..MaxNotesLength];

        var unitCost = decimal.Round(unitCostSnapshot, 4, MidpointRounding.AwayFromZero);
        return new InventoryMovement
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            StoreId = storeId,
            PartId = partId,
            MovementType = movementType,
            Quantity = roundedQty,
            UnitCostSnapshot = unitCost,
            TotalCostSnapshot = decimal.Round(roundedQty * unitCost, 4, MidpointRounding.AwayFromZero),
            BalanceAfterOnHand = decimal.Round(balanceAfterOnHand, 4, MidpointRounding.AwayFromZero),
            IdempotencyKey = trimmedKey,
            WorkOrderId = workOrderId,
            TransferPairId = transferPairId,
            ReversedMovementId = reversedMovementId,
            Notes = trimmedNotes,
            ActorUserId = actorUserId,
            CreatedAtUtc = utcNow
        };
    }
}

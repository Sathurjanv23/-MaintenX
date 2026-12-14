namespace MaintenX.Api.Domain.Inventory;

using MaintenX.Api.Domain.Tenants;

public sealed class WorkOrderPartReservation : ITenantEntity
{
    private WorkOrderPartReservation()
    {
    }

    public Guid Id { get; private set; }
    public Guid TenantId { get; private set; }
    public Guid WorkOrderId { get; private set; }
    public Guid StoreId { get; private set; }
    public Guid PartId { get; private set; }
    public decimal ReservedQuantity { get; private set; }
    public decimal ConsumedQuantity { get; private set; }
    public decimal RemainingQuantity => ReservedQuantity - ConsumedQuantity;
    public decimal UnitCostSnapshot { get; private set; }
    public WorkOrderPartReservationStatus Status { get; private set; } = WorkOrderPartReservationStatus.Active;
    public Guid CreatedByUserId { get; private set; }
    public DateTime CreatedAtUtc { get; private set; }
    public DateTime UpdatedAtUtc { get; private set; }
    public long Version { get; private set; }

    public static WorkOrderPartReservation Create(
        Guid tenantId,
        Guid workOrderId,
        Guid storeId,
        Guid partId,
        decimal quantity,
        decimal unitCostSnapshot,
        Guid createdByUserId,
        DateTime utcNow)
    {
        if (tenantId == Guid.Empty) throw new ArgumentException("TenantId is required.", nameof(tenantId));
        if (workOrderId == Guid.Empty) throw new ArgumentException("WorkOrderId is required.", nameof(workOrderId));
        if (storeId == Guid.Empty) throw new ArgumentException("StoreId is required.", nameof(storeId));
        if (partId == Guid.Empty) throw new ArgumentException("PartId is required.", nameof(partId));
        if (createdByUserId == Guid.Empty) throw new ArgumentException("CreatedByUserId is required.", nameof(createdByUserId));
        var roundedQty = decimal.Round(quantity, 4, MidpointRounding.AwayFromZero);
        if (roundedQty <= 0m) throw new ArgumentOutOfRangeException(nameof(quantity), "Quantity must be greater than zero.");
        if (unitCostSnapshot < 0m) throw new ArgumentOutOfRangeException(nameof(unitCostSnapshot), "UnitCostSnapshot cannot be negative.");

        return new WorkOrderPartReservation
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            WorkOrderId = workOrderId,
            StoreId = storeId,
            PartId = partId,
            ReservedQuantity = roundedQty,
            ConsumedQuantity = 0m,
            UnitCostSnapshot = decimal.Round(unitCostSnapshot, 4, MidpointRounding.AwayFromZero),
            Status = WorkOrderPartReservationStatus.Active,
            CreatedByUserId = createdByUserId,
            CreatedAtUtc = utcNow,
            UpdatedAtUtc = utcNow,
            Version = 1
        };
    }

    public void Consume(decimal quantity, DateTime utcNow)
    {
        if (Status is WorkOrderPartReservationStatus.Released or WorkOrderPartReservationStatus.Consumed)
        {
            throw new InvalidOperationException($"Cannot consume from reservation in status {Status}.");
        }
        var q = decimal.Round(quantity, 4, MidpointRounding.AwayFromZero);
        if (q <= 0m) throw new ArgumentOutOfRangeException(nameof(quantity), "Quantity must be greater than zero.");
        if (q > RemainingQuantity)
        {
            throw new InvalidOperationException($"Cannot consume {q}; remaining reserved quantity is {RemainingQuantity}.");
        }

        ConsumedQuantity = decimal.Round(ConsumedQuantity + q, 4, MidpointRounding.AwayFromZero);
        Status = RemainingQuantity == 0m
            ? WorkOrderPartReservationStatus.Consumed
            : WorkOrderPartReservationStatus.PartiallyConsumed;
        UpdatedAtUtc = utcNow;
        Version++;
    }

    public decimal ReleaseRemaining(DateTime utcNow)
    {
        if (Status == WorkOrderPartReservationStatus.Released) return 0m;
        var released = RemainingQuantity;
        ReservedQuantity = ConsumedQuantity;
        Status = WorkOrderPartReservationStatus.Released;
        UpdatedAtUtc = utcNow;
        Version++;
        return released;
    }
}

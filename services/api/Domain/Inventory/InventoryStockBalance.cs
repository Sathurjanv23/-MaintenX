namespace MaintenX.Api.Domain.Inventory;

using MaintenX.Api.Domain.Tenants;

public sealed class InventoryStockBalance : ITenantEntity
{
    private InventoryStockBalance()
    {
    }

    public Guid Id { get; private set; }
    public Guid TenantId { get; private set; }
    public Guid StoreId { get; private set; }
    public Guid PartId { get; private set; }
    public decimal OnHandQuantity { get; private set; }
    public decimal ReservedQuantity { get; private set; }
    public decimal AvailableQuantity => OnHandQuantity - ReservedQuantity;
    public DateTime UpdatedAtUtc { get; private set; }
    public long Version { get; private set; }

    public static InventoryStockBalance Create(Guid tenantId, Guid storeId, Guid partId, DateTime utcNow)
    {
        if (tenantId == Guid.Empty) throw new ArgumentException("TenantId is required.", nameof(tenantId));
        if (storeId == Guid.Empty) throw new ArgumentException("StoreId is required.", nameof(storeId));
        if (partId == Guid.Empty) throw new ArgumentException("PartId is required.", nameof(partId));

        return new InventoryStockBalance
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            StoreId = storeId,
            PartId = partId,
            OnHandQuantity = 0m,
            ReservedQuantity = 0m,
            UpdatedAtUtc = utcNow,
            Version = 1
        };
    }

    public void Receive(decimal quantity, DateTime utcNow)
    {
        var q = ValidatePositiveQuantity(quantity);
        OnHandQuantity = decimal.Round(OnHandQuantity + q, 4, MidpointRounding.AwayFromZero);
        UpdatedAtUtc = utcNow;
        Version++;
    }

    public void Reserve(decimal quantity, DateTime utcNow)
    {
        var q = ValidatePositiveQuantity(quantity);
        if (q > AvailableQuantity)
        {
            throw new InvalidOperationException($"Insufficient available stock to reserve {q} (available: {AvailableQuantity}).");
        }
        ReservedQuantity = decimal.Round(ReservedQuantity + q, 4, MidpointRounding.AwayFromZero);
        UpdatedAtUtc = utcNow;
        Version++;
    }

    public void ReleaseReservation(decimal quantity, DateTime utcNow)
    {
        var q = ValidatePositiveQuantity(quantity);
        if (q > ReservedQuantity)
        {
            throw new InvalidOperationException($"Cannot release {q}; only {ReservedQuantity} is reserved.");
        }
        ReservedQuantity = decimal.Round(ReservedQuantity - q, 4, MidpointRounding.AwayFromZero);
        UpdatedAtUtc = utcNow;
        Version++;
    }

    public void ConsumeReserved(decimal quantity, DateTime utcNow)
    {
        var q = ValidatePositiveQuantity(quantity);
        if (q > ReservedQuantity)
        {
            throw new InvalidOperationException($"Cannot consume {q} from reserved; only {ReservedQuantity} is reserved.");
        }
        if (q > OnHandQuantity)
        {
            throw new InvalidOperationException($"Insufficient on-hand stock to consume {q}.");
        }
        ReservedQuantity = decimal.Round(ReservedQuantity - q, 4, MidpointRounding.AwayFromZero);
        OnHandQuantity = decimal.Round(OnHandQuantity - q, 4, MidpointRounding.AwayFromZero);
        UpdatedAtUtc = utcNow;
        Version++;
    }

    public void IssueUnreserved(decimal quantity, DateTime utcNow)
    {
        var q = ValidatePositiveQuantity(quantity);
        if (q > AvailableQuantity)
        {
            throw new InvalidOperationException($"Insufficient available stock to issue {q} (available: {AvailableQuantity}).");
        }
        OnHandQuantity = decimal.Round(OnHandQuantity - q, 4, MidpointRounding.AwayFromZero);
        UpdatedAtUtc = utcNow;
        Version++;
    }

    public void AdjustDecrease(decimal quantity, DateTime utcNow)
    {
        var q = ValidatePositiveQuantity(quantity);
        if (q > AvailableQuantity)
        {
            throw new InvalidOperationException($"Cannot adjust down by {q}; only {AvailableQuantity} available unreserved stock.");
        }
        OnHandQuantity = decimal.Round(OnHandQuantity - q, 4, MidpointRounding.AwayFromZero);
        UpdatedAtUtc = utcNow;
        Version++;
    }

    private static decimal ValidatePositiveQuantity(decimal quantity)
    {
        var rounded = decimal.Round(quantity, 4, MidpointRounding.AwayFromZero);
        if (rounded <= 0m)
        {
            throw new ArgumentOutOfRangeException(nameof(quantity), "Quantity must be greater than zero.");
        }
        return rounded;
    }
}

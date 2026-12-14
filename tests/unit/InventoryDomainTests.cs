namespace MaintenX.UnitTests;

using MaintenX.Api.Domain.Inventory;
using Xunit;

public sealed class InventoryDomainTests
{
    [Fact]
    public void SparePart_NormalizesSkuAndEnforcesArchiveInvariant()
    {
        var now = DateTime.UtcNow;
        var part = SparePart.Create(Guid.NewGuid(), " belt-hvac-01 ", "V-Belt", "Drive belt", "ea", 12.34567m, 5m, now);

        Assert.Equal("BELT-HVAC-01", part.Sku);
        Assert.Equal("EA", part.UnitOfMeasure);
        Assert.Equal(12.3457m, part.UnitCost);
        Assert.Equal(SparePartStatus.Active, part.Status);

        part.Archive(now.AddMinutes(1));
        Assert.Equal(SparePartStatus.Archived, part.Status);
        Assert.Throws<InvalidOperationException>(() => part.Update("New", null, 10m, 2m, now.AddMinutes(2)));
    }

    [Fact]
    public void StockBalance_EnforcesNonNegativeAvailableAndReservationLifecycle()
    {
        var now = DateTime.UtcNow;
        var bal = InventoryStockBalance.Create(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), now);

        bal.Receive(10m, now);
        Assert.Equal(10m, bal.OnHandQuantity);
        Assert.Equal(10m, bal.AvailableQuantity);

        bal.Reserve(6m, now);
        Assert.Equal(6m, bal.ReservedQuantity);
        Assert.Equal(4m, bal.AvailableQuantity);

        Assert.Throws<InvalidOperationException>(() => bal.Reserve(5m, now));
        Assert.Throws<InvalidOperationException>(() => bal.IssueUnreserved(5m, now));

        bal.ConsumeReserved(4m, now);
        Assert.Equal(6m, bal.OnHandQuantity);
        Assert.Equal(2m, bal.ReservedQuantity);
        Assert.Equal(4m, bal.AvailableQuantity);

        bal.ReleaseReservation(2m, now);
        Assert.Equal(6m, bal.OnHandQuantity);
        Assert.Equal(0m, bal.ReservedQuantity);
        Assert.Equal(6m, bal.AvailableQuantity);
    }

    [Fact]
    public void WorkOrderPartReservation_TracksPartialConsumptionAndRelease()
    {
        var now = DateTime.UtcNow;
        var res = WorkOrderPartReservation.Create(
            Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 5m, 25.5m, Guid.NewGuid(), now);

        res.Consume(2m, now);
        Assert.Equal(WorkOrderPartReservationStatus.PartiallyConsumed, res.Status);
        Assert.Equal(3m, res.RemainingQuantity);

        var released = res.ReleaseRemaining(now);
        Assert.Equal(3m, released);
        Assert.Equal(WorkOrderPartReservationStatus.Released, res.Status);
        Assert.Equal(0m, res.RemainingQuantity);
        Assert.Throws<InvalidOperationException>(() => res.Consume(1m, now));
    }
}

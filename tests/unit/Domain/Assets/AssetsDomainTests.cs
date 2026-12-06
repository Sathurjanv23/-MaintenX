namespace MaintenX.UnitTests.Domain.Assets;

using MaintenX.Api.Domain.Assets;
using Xunit;

public class AssetsDomainTests
{
    private static readonly Guid TenantId = Guid.NewGuid();
    private static readonly Guid CategoryId = Guid.NewGuid();
    private static readonly Guid SiteId = Guid.NewGuid();
    private static readonly Guid BuildingId = Guid.NewGuid();
    private static readonly Guid FloorId = Guid.NewGuid();
    private static readonly Guid UnitId = Guid.NewGuid();
    private static readonly DateTime Now = new(2026, 12, 6, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void AssetCategory_Create_Update_Archive_Restore_EnforcesInvariants()
    {
        var category = AssetCategory.Create(TenantId, " hvac-01 ", "HVAC Equipment", "Cooling units", Now);
        Assert.Equal("HVAC-01", category.Code);
        Assert.Equal(AssetCategoryStatus.Active, category.Status);
        Assert.Equal(1, category.Version);

        // No-op update does not increment version
        Assert.False(category.UpdateMetadata("HVAC Equipment", "Cooling units", Now.AddMinutes(1)));
        Assert.Equal(1, category.Version);

        // Meaningful update increments version
        Assert.True(category.UpdateMetadata("HVAC Systems", "Heating and cooling", Now.AddMinutes(2)));
        Assert.Equal(2, category.Version);

        category.Archive(Now.AddMinutes(3));
        Assert.Equal(AssetCategoryStatus.Archived, category.Status);
        Assert.Equal(3, category.Version);

        Assert.Throws<InvalidOperationException>(() =>
            category.UpdateMetadata("Changed", null, Now.AddMinutes(4)));
        Assert.Throws<InvalidOperationException>(() => category.Archive(Now.AddMinutes(4)));

        category.Restore(Now.AddMinutes(5));
        Assert.Equal(AssetCategoryStatus.Active, category.Status);
        Assert.Null(category.ArchivedAtUtc);
        Assert.Equal(4, category.Version);
    }

    [Fact]
    public void Asset_Create_NormalizesTag_And_AllowsSiteLevelPartialLocation()
    {
        var asset = Asset.Create(
            TenantId,
            CategoryId,
            " chiller-01 ",
            "Main Chiller",
            "Primary rooftop chiller",
            "Trane",
            "CGAM-100",
            "SN-998877",
            SiteId,
            null,
            null,
            null,
            new DateOnly(2026, 1, 10),
            new DateOnly(2026, 2, 1),
            new DateOnly(2026, 2, 1),
            new DateOnly(2028, 2, 1),
            "Trane Care",
            "24-month parts and labor",
            AssetStatus.Operational,
            Now);

        Assert.Equal("CHILLER-01", asset.AssetTag);
        Assert.Equal(AssetStatus.Operational, asset.Status);
        Assert.Equal(SiteId, asset.SiteId);
        Assert.Null(asset.BuildingId);
        Assert.Equal(1, asset.Version);
    }

    [Fact]
    public void Asset_Create_RejectsInvalidPartialHierarchy_And_InvalidDates()
    {
        // Floor without Building
        Assert.Throws<ArgumentException>(() => Asset.Create(
            TenantId, CategoryId, "TAG-1", "Pump", null, null, null, null,
            SiteId, null, FloorId, null, null, null, null, null, null, null, AssetStatus.Operational, Now));

        // Unit without Floor
        Assert.Throws<ArgumentException>(() => Asset.Create(
            TenantId, CategoryId, "TAG-1", "Pump", null, null, null, null,
            SiteId, BuildingId, null, UnitId, null, null, null, null, null, null, AssetStatus.Operational, Now));

        // Installation before Purchase
        Assert.Throws<ArgumentException>(() => Asset.Create(
            TenantId, CategoryId, "TAG-1", "Pump", null, null, null, null,
            SiteId, null, null, null,
            new DateOnly(2026, 5, 10), new DateOnly(2026, 5, 1), null, null, null, null, AssetStatus.Operational, Now));

        // WarrantyEnd before WarrantyStart
        Assert.Throws<ArgumentException>(() => Asset.Create(
            TenantId, CategoryId, "TAG-1", "Pump", null, null, null, null,
            SiteId, null, null, null,
            null, null, new DateOnly(2026, 6, 1), new DateOnly(2026, 5, 31), null, null, AssetStatus.Operational, Now));

        // Initial Retired/Archived prohibited
        Assert.Throws<ArgumentException>(() => Asset.Create(
            TenantId, CategoryId, "TAG-1", "Pump", null, null, null, null,
            SiteId, null, null, null,
            null, null, null, null, null, null, AssetStatus.Archived, Now));
    }

    [Fact]
    public void Asset_LifecycleTransitions_EnforceStateMachine()
    {
        var asset = Asset.Create(
            TenantId, CategoryId, "GEN-01", "Backup Generator", null, null, null, null,
            SiteId, BuildingId, FloorId, UnitId,
            null, null, null, null, null, null, AssetStatus.Operational, Now);

        Assert.False(asset.ChangeStatus(AssetStatus.Operational, Now.AddMinutes(1)));
        Assert.True(asset.ChangeStatus(AssetStatus.UnderMaintenance, Now.AddMinutes(2)));
        Assert.Equal(2, asset.Version);

        Assert.True(asset.ChangeStatus(AssetStatus.Retired, Now.AddMinutes(3)));
        Assert.Throws<InvalidOperationException>(() => asset.ChangeStatus(AssetStatus.Operational, Now.AddMinutes(4)));
        Assert.Throws<InvalidOperationException>(() => asset.ChangeStatus(AssetStatus.Archived, Now.AddMinutes(4)));

        // Retired -> OutOfService is allowed for inspection before returning to service
        Assert.True(asset.ChangeStatus(AssetStatus.OutOfService, Now.AddMinutes(5)));
        Assert.True(asset.ChangeStatus(AssetStatus.Operational, Now.AddMinutes(6)));

        asset.Archive(Now.AddMinutes(7));
        Assert.Equal(AssetStatus.Archived, asset.Status);
        Assert.Throws<InvalidOperationException>(() => asset.ChangeStatus(AssetStatus.Operational, Now.AddMinutes(8)));
        Assert.Throws<InvalidOperationException>(() => asset.MoveLocation(SiteId, null, null, null, Now.AddMinutes(8)));

        asset.Restore(Now.AddMinutes(9));
        Assert.Equal(AssetStatus.OutOfService, asset.Status);
        Assert.Null(asset.ArchivedAtUtc);
    }

    [Fact]
    public void Asset_GetWarrantyStatus_CalculatesDeterministicStates()
    {
        var noWarranty = Asset.Create(
            TenantId, CategoryId, "NO-WAR", "Valve", null, null, null, null,
            SiteId, null, null, null, null, null, null, null, null, null, AssetStatus.Operational, Now);
        Assert.Equal(WarrantyStatus.Unknown, noWarranty.GetWarrantyStatus(new DateOnly(2026, 12, 6)));

        var withWarranty = Asset.Create(
            TenantId, CategoryId, "WAR-01", "Boiler", null, null, null, null,
            SiteId, null, null, null, null, null,
            new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 20), "Bosch", null, AssetStatus.Operational, Now);

        Assert.Equal(WarrantyStatus.NotStarted, withWarranty.GetWarrantyStatus(new DateOnly(2025, 12, 31)));
        Assert.Equal(WarrantyStatus.Active, withWarranty.GetWarrantyStatus(new DateOnly(2026, 6, 1)));
        Assert.Equal(WarrantyStatus.ExpiringSoon, withWarranty.GetWarrantyStatus(new DateOnly(2026, 12, 6)));
        Assert.Equal(WarrantyStatus.Expired, withWarranty.GetWarrantyStatus(new DateOnly(2026, 12, 21)));
    }
}

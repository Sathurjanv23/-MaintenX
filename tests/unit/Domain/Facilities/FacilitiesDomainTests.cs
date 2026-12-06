namespace MaintenX.UnitTests.Domain.Facilities;

using MaintenX.Api.Domain.Facilities;
using Xunit;

public sealed class FacilitiesDomainTests
{
    [Fact]
    public void Hierarchy_Creation_NormalizesCodesAndPropagatesTenantIds()
    {
        var tenantId = Guid.NewGuid();
        var now = DateTime.UtcNow;

        var site = Site.Create(tenantId, " hq-01 ", "Main Campus", timeZoneId: "America/New_York", utcNow: now);
        Assert.Equal("HQ-01", site.Code);
        Assert.Equal(tenantId, site.TenantId);
        Assert.Equal(FacilityLifecycleStatus.Active, site.Status);
        Assert.Equal(1L, site.Version);

        var building = Building.Create(site, " bld-a ", "North Wing", utcNow: now);
        Assert.Equal(tenantId, building.TenantId);
        Assert.Equal(site.Id, building.SiteId);
        Assert.Equal("BLD-A", building.Code);

        var basement = Floor.Create(building, -2, " b2 ", "Sub-Basement 2", utcNow: now);
        var ground = Floor.Create(building, 0, " g ", "Ground Lobby", utcNow: now);
        Assert.Equal(-2, basement.FloorNumber);
        Assert.Equal(0, ground.FloorNumber);
        Assert.Equal(site.Id, basement.SiteId);
        Assert.Equal(building.Id, basement.BuildingId);

        var unit = FacilityUnit.Create(basement, " rm-01 ", "Chiller Plant", "MechanicalRoom", utcNow: now);
        Assert.Equal(tenantId, unit.TenantId);
        Assert.Equal(site.Id, unit.SiteId);
        Assert.Equal(building.Id, unit.BuildingId);
        Assert.Equal(basement.Id, unit.FloorId);
        Assert.Equal("RM-01", unit.Code);
    }

    [Fact]
    public void Site_Update_NoOpDoesNotIncrementVersion()
    {
        var now = DateTime.UtcNow;
        var site = Site.Create(Guid.NewGuid(), "HQ-01", "Main Campus", utcNow: now);

        var changed = site.UpdateMetadata("Main Campus", null, null, null, null, null, null, "UTC", null, null, null, now.AddMinutes(1));
        Assert.False(changed);
        Assert.Equal(1L, site.Version);

        var updated = site.UpdateMetadata("Main Campus Updated", "Desc", null, null, null, null, null, null, null, null, null, now.AddMinutes(2));
        Assert.True(updated);
        Assert.Equal(2L, site.Version);
    }

    [Fact]
    public void ArchivedParent_BlocksChildCreationAndChildRestore()
    {
        var now = DateTime.UtcNow;
        var site = Site.Create(Guid.NewGuid(), "HQ-01", "Campus", utcNow: now);
        var building = Building.Create(site, "BLD-1", "Building 1", utcNow: now);
        var floor = Floor.Create(building, 1, "F1", "Floor 1", utcNow: now);
        var unit = FacilityUnit.Create(floor, "U1", "Room 101", utcNow: now);

        Assert.True(unit.Archive(now));
        Assert.True(floor.Archive(now));
        Assert.True(building.Archive(now));
        Assert.True(site.Archive(now));

        Assert.Throws<InvalidOperationException>(() => Building.Create(site, "BLD-2", "Building 2", utcNow: now));
        Assert.Throws<InvalidOperationException>(() => building.Restore(site, now));
        Assert.Throws<InvalidOperationException>(() => floor.Restore(building, now));
        Assert.Throws<InvalidOperationException>(() => unit.Restore(floor, now));
        Assert.Throws<InvalidOperationException>(() => site.UpdateMetadata("New", null, null, null, null, null, null, null, null, null, null, now));
    }

    [Fact]
    public void Floor_OutOfRangeNumber_Throws()
    {
        var site = Site.Create(Guid.NewGuid(), "HQ-01", "Campus");
        var building = Building.Create(site, "BLD-1", "Building 1");

        Assert.Throws<ArgumentOutOfRangeException>(() => Floor.Create(building, -21, "B21", "Too Deep"));
        Assert.Throws<ArgumentOutOfRangeException>(() => Floor.Create(building, 201, "F201", "Too High"));
    }

    [Fact]
    public void InvalidCodesAndEmptyTenant_Throw()
    {
        Assert.Throws<ArgumentException>(() => Site.Create(Guid.Empty, "HQ-01", "Campus"));
        Assert.Throws<ArgumentException>(() => Site.Create(Guid.NewGuid(), "bad code!", "Campus"));
        Assert.Throws<ArgumentException>(() => Site.Create(Guid.NewGuid(), "-BAD", "Campus"));
    }
}

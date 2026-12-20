namespace MaintenX.UnitTests;

using MaintenX.Api.Domain.Vendors;
using Xunit;

public sealed class VendorDomainTests
{
    private static readonly DateTime Now = new(2026, 12, 20, 11, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void VendorOrganization_Grant_And_Assignment_EnforceLifecycleAndExpiry()
    {
        var tenantId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        var managerId = Guid.NewGuid();
        var woId = Guid.NewGuid();

        var vendor = VendorOrganization.Create(tenantId, "  vnd-hvac-01 ", "Apex HVAC", "HVAC", "Ops@ApexHvac.com", Now);
        Assert.Equal("VND-HVAC-01", vendor.Code);
        Assert.Equal("ops@apexhvac.com", vendor.ContactEmail);
        Assert.Equal(VendorStatus.Active, vendor.Status);

        var grant = VendorContactGrant.Create(tenantId, vendor.Id, userId, managerId, Now.AddDays(30), Now);
        Assert.True(grant.IsCurrentlyActive(Now));
        Assert.False(grant.IsCurrentlyActive(Now.AddDays(31)));
        grant.Revoke(Now.AddDays(1));
        Assert.False(grant.IsCurrentlyActive(Now.AddDays(2)));

        var assign = VendorWorkOrderAssignment.Create(tenantId, vendor.Id, woId, managerId, 450m, Now);
        Assert.Equal(VendorAssignmentStatus.Assigned, assign.Status);

        assign.Acknowledge("Will arrive at 09:00", Now.AddHours(1));
        Assert.Equal(VendorAssignmentStatus.Acknowledged, assign.Status);

        assign.StartWork("On site", Now.AddHours(2));
        Assert.Equal(VendorAssignmentStatus.InProgress, assign.Status);

        assign.SubmitCompletion("INV-2026-01", 475m, "Replaced compressor", Now.AddHours(4));
        Assert.Equal(VendorAssignmentStatus.Completed, assign.Status);
        Assert.Equal("INV-2026-01", assign.InvoiceReference);
        Assert.Equal(475m, assign.InvoiceAmount);

        Assert.Throws<InvalidOperationException>(() => assign.Revoke(Now.AddHours(5)));
    }
}

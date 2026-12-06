namespace MaintenX.UnitTests.Domain.WorkOrders;

using MaintenX.Api.Domain.WorkOrders;
using Xunit;

public class WorkOrdersDomainTests
{
    private static readonly Guid TenantId = Guid.NewGuid();
    private static readonly Guid RequesterId = Guid.NewGuid();
    private static readonly Guid TechId = Guid.NewGuid();
    private static readonly Guid VerifierId = Guid.NewGuid();
    private static readonly Guid SiteId = Guid.NewGuid();
    private static readonly DateTime Now = new(2026, 12, 6, 15, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void WorkOrder_FullLifecycle_EnforcesTransitionsAndSeparationOfDuties()
    {
        var wo = WorkOrder.Create(
            TenantId, "wo-000001", "Chiller vibration alert", "Excessive vibration on rooftop chiller",
            WorkOrderCategory.Hvac, WorkOrderPriority.High, RequesterId,
            SiteId, null, null, null, Guid.NewGuid(),
            Now.AddHours(1), Now.AddHours(8), "idem-1", Now);

        Assert.Equal("WO-000001", wo.ReferenceNumber);
        Assert.Equal(WorkOrderStatus.Open, wo.Status);
        Assert.Equal(1, wo.Version);

        // No-op metadata update does not bump version
        Assert.False(wo.UpdateMetadata("Chiller vibration alert", "Excessive vibration on rooftop chiller",
            WorkOrderCategory.Hvac, Now.AddHours(1), Now.AddHours(8), Now.AddMinutes(1)));
        Assert.Equal(1, wo.Version);

        // Cannot start work before assignment
        Assert.Throws<InvalidOperationException>(() => wo.StartWork(TechId, Now.AddMinutes(2)));

        // Triage -> Assign -> Start -> Hold -> Resume -> SubmitResolution -> VerifyAndClose
        Assert.True(wo.Triage(WorkOrderPriority.Emergency, Now.AddHours(4), Now.AddMinutes(3)));
        Assert.Equal(WorkOrderStatus.Triaged, wo.Status);

        Assert.True(wo.Assign(TechId, Now.AddMinutes(4)));
        Assert.Equal(WorkOrderStatus.Assigned, wo.Status);

        wo.StartWork(TechId, Now.AddMinutes(5));
        Assert.Equal(WorkOrderStatus.InProgress, wo.Status);

        wo.PutOnHold("Waiting for bearing part", Now.AddMinutes(6));
        Assert.Equal(WorkOrderStatus.OnHold, wo.Status);

        wo.ResumeWork(Now.AddMinutes(7));
        Assert.Equal(WorkOrderStatus.InProgress, wo.Status);

        wo.SubmitResolution("Replaced fan bearing and balanced rotor", 90, 150m, 85m, Now.AddMinutes(8));
        Assert.Equal(WorkOrderStatus.PendingVerification, wo.Status);
        Assert.Equal(90, wo.LaborMinutes);

        // Separation of duties: assignee cannot verify own work
        Assert.Throws<InvalidOperationException>(() => wo.VerifyAndClose(TechId, "Self check", Now.AddMinutes(9)));

        wo.VerifyAndClose(VerifierId, "Verified vibration within tolerance", Now.AddMinutes(10));
        Assert.Equal(WorkOrderStatus.Closed, wo.Status);

        // Closed work order cannot be modified or cancelled
        Assert.Throws<InvalidOperationException>(() =>
            wo.UpdateMetadata("Changed", "Desc", WorkOrderCategory.Hvac, null, null, Now.AddMinutes(11)));
        Assert.Throws<InvalidOperationException>(() => wo.Cancel("Too late", Now.AddMinutes(11)));

        // Can be reopened and cancelled
        wo.Reopen("Vibration returned", Now.AddMinutes(12));
        Assert.Equal(WorkOrderStatus.Reopened, wo.Status);
        wo.Cancel("Replaced unit instead", Now.AddMinutes(13));
        Assert.Equal(WorkOrderStatus.Cancelled, wo.Status);
    }

    [Fact]
    public void WorkOrder_Create_RejectsInvalidDatesHierarchyAndReference()
    {
        Assert.Throws<ArgumentException>(() => WorkOrder.Create(
            TenantId, "BAD-REF", "Title", "Desc", WorkOrderCategory.General, WorkOrderPriority.Low,
            RequesterId, SiteId, null, null, null, null, null, null, null, Now));

        Assert.Throws<ArgumentException>(() => WorkOrder.Create(
            TenantId, "WO-000002", "Title", "Desc", WorkOrderCategory.General, WorkOrderPriority.Low,
            RequesterId, SiteId, null, null, null, null, Now.AddHours(5), Now.AddHours(1), null, Now));

        Assert.Throws<ArgumentException>(() => WorkOrder.ValidateLaborAndCosts(-1, 0m, 0m));
        Assert.Throws<ArgumentException>(() => WorkOrder.ValidateLaborAndCosts(0, -1m, 0m));
    }

    [Fact]
    public void TenantSiteAssignment_GrantAndRevoke_EnforcesLifecycle()
    {
        var assignment = TenantSiteAssignment.Grant(TenantId, Guid.NewGuid(), SiteId, VerifierId, Now);
        Assert.True(assignment.IsActive);
        Assert.True(assignment.Revoke(Now.AddMinutes(5)));
        Assert.False(assignment.IsActive);
        Assert.False(assignment.Revoke(Now.AddMinutes(6)));
    }
}

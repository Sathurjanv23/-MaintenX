namespace MaintenX.UnitTests.Domain.WorkOrders;

using MaintenX.Api.Domain.Authorization;
using MaintenX.Api.Domain.Tenants;
using Xunit;

public class WorkOrdersPermissionTests
{
    [Fact]
    public void TenantRoles_HaveLeastPrivilegeWorkOrderAndSiteAssignmentPermissions()
    {
        Assert.True(TenantRolePermissionMap.HasPermission(TenantMembershipRole.Owner, PermissionCatalog.Tenant.WorkOrdersVerify));
        Assert.True(TenantRolePermissionMap.HasPermission(TenantMembershipRole.Owner, PermissionCatalog.Tenant.SitesAssignmentsManage));

        Assert.True(TenantRolePermissionMap.HasPermission(TenantMembershipRole.Administrator, PermissionCatalog.Tenant.WorkOrdersAssign));
        Assert.True(TenantRolePermissionMap.HasPermission(TenantMembershipRole.Administrator, PermissionCatalog.Tenant.WorkOrdersManage));
        Assert.True(TenantRolePermissionMap.HasPermission(TenantMembershipRole.Administrator, PermissionCatalog.Tenant.SitesAssignmentsManage));

        Assert.True(TenantRolePermissionMap.HasPermission(TenantMembershipRole.Member, PermissionCatalog.Tenant.WorkOrdersRead));
        Assert.True(TenantRolePermissionMap.HasPermission(TenantMembershipRole.Member, PermissionCatalog.Tenant.WorkOrdersCreate));
        Assert.True(TenantRolePermissionMap.HasPermission(TenantMembershipRole.Member, PermissionCatalog.Tenant.WorkOrdersComplete));

        Assert.False(TenantRolePermissionMap.HasPermission(TenantMembershipRole.Member, PermissionCatalog.Tenant.WorkOrdersAssign));
        Assert.False(TenantRolePermissionMap.HasPermission(TenantMembershipRole.Member, PermissionCatalog.Tenant.WorkOrdersManage));
        Assert.False(TenantRolePermissionMap.HasPermission(TenantMembershipRole.Member, PermissionCatalog.Tenant.WorkOrdersVerify));
        Assert.False(TenantRolePermissionMap.HasPermission(TenantMembershipRole.Member, PermissionCatalog.Tenant.SitesAssignmentsManage));
    }

    [Fact]
    public void PlatformAdmin_DoesNotReceiveTenantWorkOrderPermissions()
    {
        Assert.False(PlatformRolePermissionMap.HasPermission(PlatformRole.PlatformAdministrator, PermissionCatalog.Tenant.WorkOrdersRead));
        Assert.False(PlatformRolePermissionMap.HasPermission(PlatformRole.PlatformAdministrator, PermissionCatalog.Tenant.WorkOrdersManage));
        Assert.False(PlatformRolePermissionMap.HasPermission(PlatformRole.PlatformAdministrator, PermissionCatalog.Tenant.SitesAssignmentsManage));
    }
}

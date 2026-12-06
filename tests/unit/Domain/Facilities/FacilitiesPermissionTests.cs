namespace MaintenX.UnitTests.Domain.Facilities;

using MaintenX.Api.Domain.Authorization;
using MaintenX.Api.Domain.Tenants;
using Xunit;

public sealed class FacilitiesPermissionTests
{
    [Fact]
    public void FacilityPermissions_AreRegisteredAndMappedByRole()
    {
        Assert.True(PermissionCatalog.IsRegistered(PermissionCatalog.Tenant.FacilitiesRead));
        Assert.True(PermissionCatalog.IsRegistered(PermissionCatalog.Tenant.FacilitiesManage));

        Assert.True(TenantRolePermissionMap.HasPermission(TenantMembershipRole.Owner, PermissionCatalog.Tenant.FacilitiesRead));
        Assert.True(TenantRolePermissionMap.HasPermission(TenantMembershipRole.Owner, PermissionCatalog.Tenant.FacilitiesManage));

        Assert.True(TenantRolePermissionMap.HasPermission(TenantMembershipRole.Administrator, PermissionCatalog.Tenant.FacilitiesRead));
        Assert.True(TenantRolePermissionMap.HasPermission(TenantMembershipRole.Administrator, PermissionCatalog.Tenant.FacilitiesManage));

        Assert.True(TenantRolePermissionMap.HasPermission(TenantMembershipRole.Member, PermissionCatalog.Tenant.FacilitiesRead));
        Assert.False(TenantRolePermissionMap.HasPermission(TenantMembershipRole.Member, PermissionCatalog.Tenant.FacilitiesManage));
    }
}

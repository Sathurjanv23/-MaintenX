namespace MaintenX.UnitTests.Domain.Assets;

using MaintenX.Api.Domain.Authorization;
using MaintenX.Api.Domain.Tenants;
using Xunit;

public class AssetsPermissionTests
{
    [Fact]
    public void TenantRoles_HaveExpectedAssetPermissions()
    {
        Assert.True(TenantRolePermissionMap.HasPermission(TenantMembershipRole.Owner, PermissionCatalog.Tenant.AssetsRead));
        Assert.True(TenantRolePermissionMap.HasPermission(TenantMembershipRole.Owner, PermissionCatalog.Tenant.AssetsManage));

        Assert.True(TenantRolePermissionMap.HasPermission(TenantMembershipRole.Administrator, PermissionCatalog.Tenant.AssetsRead));
        Assert.True(TenantRolePermissionMap.HasPermission(TenantMembershipRole.Administrator, PermissionCatalog.Tenant.AssetsManage));

        Assert.True(TenantRolePermissionMap.HasPermission(TenantMembershipRole.Member, PermissionCatalog.Tenant.AssetsRead));
        Assert.False(TenantRolePermissionMap.HasPermission(TenantMembershipRole.Member, PermissionCatalog.Tenant.AssetsManage));
    }

    [Fact]
    public void PlatformAdmin_DoesNotReceiveTenantAssetPermissions()
    {
        Assert.False(PlatformRolePermissionMap.HasPermission(PlatformRole.PlatformAdministrator, PermissionCatalog.Tenant.AssetsRead));
        Assert.False(PlatformRolePermissionMap.HasPermission(PlatformRole.PlatformAdministrator, PermissionCatalog.Tenant.AssetsManage));
    }
}

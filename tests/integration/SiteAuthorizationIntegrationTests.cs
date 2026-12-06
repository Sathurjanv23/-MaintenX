namespace MaintenX.IntegrationTests;

using MaintenX.Api.Application.Authorization.Contracts;
using MaintenX.Api.Application.Authorization.Services;
using MaintenX.Api.Application.Tenancy.Context;
using MaintenX.Api.Application.WorkOrders.Services;
using MaintenX.Api.Domain.Auth;
using MaintenX.Api.Domain.Authorization;
using MaintenX.Api.Domain.Facilities;
using MaintenX.Api.Domain.Tenants;
using MaintenX.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Xunit;

public sealed class SiteAuthorizationIntegrationTests : IAsyncLifetime
{
    private readonly IConfiguration _configuration;
    private readonly string _adminConnectionString;
    private readonly string _testConnectionString;
    private string _databaseName = string.Empty;
    private string _isolatedConnectionString = string.Empty;

    public SiteAuthorizationIntegrationTests()
    {
        _configuration = new ConfigurationBuilder()
            .AddJsonFile("appsettings.json", optional: true)
            .AddJsonFile("appsettings.Development.json", optional: true)
            .AddEnvironmentVariables()
            .Build();

        var (admin, test) = TestDatabaseGuard.ValidateConnectionConfiguration(_configuration);
        _adminConnectionString = admin;
        _testConnectionString = test;
    }

    public async Task InitializeAsync()
    {
        var (dbName, connStr) = await TestDatabaseGuard.ProvisionAndInitializeAsync(
            _adminConnectionString,
            _testConnectionString,
            _configuration,
            async conn =>
            {
                var options = new DbContextOptionsBuilder<MaintenXDbContext>().UseNpgsql(conn).Options;
                using var context = new MaintenXDbContext(options);
                await context.Database.MigrateAsync();
            });

        _databaseName = dbName;
        _isolatedConnectionString = connStr;
    }

    public async Task DisposeAsync()
    {
        if (!string.IsNullOrWhiteSpace(_databaseName))
        {
            await TestDatabaseGuard.DropDatabaseSafelyAsync(_databaseName, _adminConnectionString);
        }
    }

    private MaintenXDbContext CreateDbContext(ITenantContextAccessor? accessor = null) =>
        new(new DbContextOptionsBuilder<MaintenXDbContext>().UseNpgsql(_isolatedConnectionString).Options, accessor);

    private sealed class StubEvaluator(Guid tenantId, Guid userId, TenantMembershipRole role) : ITenantPermissionEvaluator
    {
        public Task<PermissionEvaluationResult> EvaluateAsync(
            PermissionKey? permission,
            Guid? expectedTenantId = null,
            CancellationToken cancellationToken = default)
        {
            var allowed = permission is not null && TenantRolePermissionMap.HasPermission(role, permission);
            return Task.FromResult(allowed
                ? PermissionEvaluationResult.AllowTenant(userId, tenantId, Guid.NewGuid(), role, permission!)
                : PermissionEvaluationResult.DenyTenant("Denied", permission, tenantId));
        }
    }

    [Fact]
    public async Task MemberSiteAccess_IsDenyByDefault_AndEnforcedThroughGrantAndRevoke()
    {
        var now = DateTime.UtcNow;
        var tenant = Tenant.Create("site-auth", "Site Auth Org", TenantStatus.Active);
        var ownerUser = User.Create("owner@siteauth.test", "hash", UserStatus.Active, now);
        var memberUser = User.Create("tech@siteauth.test", "hash", UserStatus.Active, now);
        var ownerMembership = TenantMembership.Create(tenant.Id, ownerUser.Id, TenantMembershipRole.Owner, TenantMembershipStatus.Active);
        var memberMembership = TenantMembership.Create(tenant.Id, memberUser.Id, TenantMembershipRole.Member, TenantMembershipStatus.Active);

        using (var seed = CreateDbContext())
        {
            seed.Users.AddRange(ownerUser, memberUser);
            seed.Tenants.Add(tenant);
            using (var bypass = seed.CreatePrivilegedTenantBypassScope("Seed memberships"))
            {
                seed.TenantMemberships.AddRange(ownerMembership, memberMembership);
                await seed.SaveChangesAsync();
            }
        }

        var accessor = new TenantContextAccessor();
        accessor.SetContext(new TenantContext(tenant.Id, tenant.Slug, tenant.DisplayName, ownerUser.Id, ownerMembership.Id, TenantMembershipRole.Owner, TenantMembershipStatus.Active, now));

        var site1 = Site.Create(tenant.Id, "S1", "Site 1", utcNow: now);
        var site2 = Site.Create(tenant.Id, "S2", "Site 2", utcNow: now);
        using (var db = CreateDbContext(accessor))
        {
            db.Sites.AddRange(site1, site2);
            await db.SaveChangesAsync();

            var ownerSvc = new SiteAccessEvaluator(db, new StubEvaluator(tenant.Id, ownerUser.Id, TenantMembershipRole.Owner), TimeProvider.System);
            var memberDeniedSvc = new SiteAccessEvaluator(db, new StubEvaluator(tenant.Id, memberUser.Id, TenantMembershipRole.Member), TimeProvider.System);

            // Owner has tenant-wide authority
            Assert.True(await ownerSvc.HasSiteAccessAsync(tenant.Id, ownerMembership.Id, TenantMembershipRole.Owner, site1.Id));
            Assert.Null(await ownerSvc.GetAuthorizedSiteIdsAsync(tenant.Id, ownerMembership.Id, TenantMembershipRole.Owner));

            // Member is deny-by-default before assignment
            Assert.False(await ownerSvc.HasSiteAccessAsync(tenant.Id, memberMembership.Id, TenantMembershipRole.Member, site1.Id));
            Assert.Empty((await ownerSvc.GetAuthorizedSiteIdsAsync(tenant.Id, memberMembership.Id, TenantMembershipRole.Member))!);

            // Member cannot grant site assignment
            var memberGrant = await memberDeniedSvc.GrantSiteAssignmentAsync(new GrantSiteAssignmentRequest(memberMembership.Id, site1.Id));
            Assert.False(memberGrant.IsSuccess);
            Assert.Equal(403, (int)memberGrant.ErrorKind);

            // Owner grants site1 only
            var grant = await ownerSvc.GrantSiteAssignmentAsync(new GrantSiteAssignmentRequest(memberMembership.Id, site1.Id));
            Assert.True(grant.IsSuccess);
            Assert.True(await ownerSvc.HasSiteAccessAsync(tenant.Id, memberMembership.Id, TenantMembershipRole.Member, site1.Id));
            Assert.False(await ownerSvc.HasSiteAccessAsync(tenant.Id, memberMembership.Id, TenantMembershipRole.Member, site2.Id));

            // Revoke removes access
            var revoke = await ownerSvc.RevokeSiteAssignmentAsync(grant.Data!.Id);
            Assert.True(revoke.IsSuccess);
            Assert.False(await ownerSvc.HasSiteAccessAsync(tenant.Id, memberMembership.Id, TenantMembershipRole.Member, site1.Id));
        }
    }
}

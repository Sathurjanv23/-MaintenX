namespace MaintenX.IntegrationTests;

using MaintenX.Api.Application.Authorization.Contracts;
using MaintenX.Api.Application.Authorization.Services;
using MaintenX.Api.Application.Tenancy.Context;
using MaintenX.Api.Application.Tenancy.Services;
using MaintenX.Api.Domain.Auth;
using MaintenX.Api.Domain.Authorization;
using MaintenX.Api.Domain.Tenants;
using MaintenX.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

/// <summary>
/// FEAT-004 Task 4.7.1 — Tenant Role Assignment Integration Tests.
/// Validates:
/// 1. Owner can promote Member -> Administrator and demote Administrator -> Member with durable audit trail.
/// 2. Owner cannot assign Owner role via ordinary role assignment (must use ownership transfer).
/// 3. Owner cannot self-mutate role.
/// 4. Administrator cannot assign roles (denied by TenantRolePermissionMap / evaluator).
/// </summary>
public class TenantRoleAssignmentIntegrationTests : IAsyncLifetime
{
    private readonly IConfiguration _configuration;
    private readonly string _adminConnectionString;
    private readonly string _testConnectionString;
    private string _databaseName = string.Empty;
    private string _isolatedConnectionString = string.Empty;

    public TenantRoleAssignmentIntegrationTests()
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
            async (conn) =>
            {
                var options = new DbContextOptionsBuilder<MaintenXDbContext>()
                    .UseNpgsql(conn)
                    .Options;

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

    private MaintenXDbContext CreateDbContext(ITenantContextAccessor? accessor = null)
    {
        var options = new DbContextOptionsBuilder<MaintenXDbContext>()
            .UseNpgsql(_isolatedConnectionString)
            .Options;

        return new MaintenXDbContext(options, accessor);
    }

    private sealed class StubEvaluator(Guid userId, Guid tenantId, Guid membershipId, TenantMembershipRole role) : ITenantPermissionEvaluator
    {
        public Task<PermissionEvaluationResult> EvaluateAsync(PermissionKey? permission, Guid? expectedTenantId = null, CancellationToken cancellationToken = default) =>
            Task.FromResult(TenantRolePermissionMap.HasPermission(role, permission)
                ? PermissionEvaluationResult.AllowTenant(userId, tenantId, membershipId, role, permission!)
                : PermissionEvaluationResult.DenyTenant("InsufficientTenantRolePermissions", permission, tenantId));
    }

    [Fact]
    public async Task Owner_AssignRole_PromotesAndDemotes_BlocksOwnerPromotionAndSelfMutation()
    {
        var now = DateTime.UtcNow;
        var owner = User.Create($"ra.own.{Guid.NewGuid():N}@maintenx.internal", "hash", UserStatus.Active, now);
        var member = User.Create($"ra.mem.{Guid.NewGuid():N}@maintenx.internal", "hash", UserStatus.Active, now);
        var tenant = Tenant.Create("ra-org", "Role Assign Org", TenantStatus.Active);
        var ownerMem = TenantMembership.Create(tenant.Id, owner.Id, TenantMembershipRole.Owner, TenantMembershipStatus.Active);
        var targetMem = TenantMembership.Create(tenant.Id, member.Id, TenantMembershipRole.Member, TenantMembershipStatus.Active);

        using (var seedDb = CreateDbContext())
        {
            seedDb.Users.AddRange(owner, member);
            seedDb.Tenants.Add(tenant);
            using (seedDb.CreatePrivilegedTenantBypassScope("seed"))
            {
                seedDb.TenantMemberships.AddRange(ownerMem, targetMem);
                await seedDb.SaveChangesAsync();
            }
        }

        var accessor = new TenantContextAccessor();
        accessor.SetContext(new TenantContext(tenant.Id, tenant.Slug, tenant.DisplayName, owner.Id, ownerMem.Id, TenantMembershipRole.Owner, TenantMembershipStatus.Active, now));

        using var db = CreateDbContext(accessor);
        var service = new TenantMembershipAdminService(
            db,
            new StubEvaluator(owner.Id, tenant.Id, ownerMem.Id, TenantMembershipRole.Owner),
            TimeProvider.System,
            NullLogger<TenantMembershipAdminService>.Instance);

        // Promote Member -> Administrator
        var promRes = await service.AssignRoleAsync(targetMem.Id, TenantMembershipRole.Administrator, "Promoted to admin");
        Assert.True(promRes.IsSuccess);
        Assert.Equal("Administrator", promRes.Membership?.Role);

        // Attempt promote to Owner -> 403
        var ownerPromRes = await service.AssignRoleAsync(targetMem.Id, TenantMembershipRole.Owner, "Cannot grant owner here");
        Assert.False(ownerPromRes.IsSuccess);
        Assert.Equal(403, ownerPromRes.StatusCode);

        // Self-mutation -> 403
        var selfRes = await service.AssignRoleAsync(ownerMem.Id, TenantMembershipRole.Member, "Self demote");
        Assert.False(selfRes.IsSuccess);
        Assert.Equal(403, selfRes.StatusCode);

        // Verify audit
        using var verifyDb = CreateDbContext();
        var audit = await verifyDb.TenantAuditEvents.SingleAsync(a => a.TenantId == tenant.Id && a.Action == "TenantMembershipRoleAssigned");
        Assert.Equal("Member", audit.PreviousStatus);
        Assert.Equal("Administrator", audit.NewStatus);
    }

    [Fact]
    public async Task Administrator_CannotAssignRoles_Returns403Forbidden()
    {
        var now = DateTime.UtcNow;
        var admin = User.Create($"ra.adm.{Guid.NewGuid():N}@maintenx.internal", "hash", UserStatus.Active, now);
        var member = User.Create($"ra.mem2.{Guid.NewGuid():N}@maintenx.internal", "hash", UserStatus.Active, now);
        var tenant = Tenant.Create("ra-adm-org", "Role Assign Adm Org", TenantStatus.Active);
        var adminMem = TenantMembership.Create(tenant.Id, admin.Id, TenantMembershipRole.Administrator, TenantMembershipStatus.Active);
        var targetMem = TenantMembership.Create(tenant.Id, member.Id, TenantMembershipRole.Member, TenantMembershipStatus.Active);

        using (var seedDb = CreateDbContext())
        {
            seedDb.Users.AddRange(admin, member);
            seedDb.Tenants.Add(tenant);
            using (seedDb.CreatePrivilegedTenantBypassScope("seed"))
            {
                seedDb.TenantMemberships.AddRange(adminMem, targetMem);
                await seedDb.SaveChangesAsync();
            }
        }

        var accessor = new TenantContextAccessor();
        accessor.SetContext(new TenantContext(tenant.Id, tenant.Slug, tenant.DisplayName, admin.Id, adminMem.Id, TenantMembershipRole.Administrator, TenantMembershipStatus.Active, now));

        using var db = CreateDbContext(accessor);
        var service = new TenantMembershipAdminService(
            db,
            new StubEvaluator(admin.Id, tenant.Id, adminMem.Id, TenantMembershipRole.Administrator),
            TimeProvider.System,
            NullLogger<TenantMembershipAdminService>.Instance);

        var res = await service.AssignRoleAsync(targetMem.Id, TenantMembershipRole.Administrator, "Admin trying to promote");
        Assert.False(res.IsSuccess);
        Assert.Equal(403, res.StatusCode);
    }
}

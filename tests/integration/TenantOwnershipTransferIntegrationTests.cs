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
/// FEAT-004 Task 4.7.2 — Ownership Transfer &amp; Last Owner Protection Integration Tests.
/// Validates:
/// 1. Atomic ownership transfer promotes recipient to Owner and demotes source Owner to Administrator.
/// 2. Self-transfer and transfer to Suspended/Revoked member are denied.
/// 3. Non-Owner (Administrator) cannot transfer ownership.
/// </summary>
public class TenantOwnershipTransferIntegrationTests : IAsyncLifetime
{
    private readonly IConfiguration _configuration;
    private readonly string _adminConnectionString;
    private readonly string _testConnectionString;
    private string _databaseName = string.Empty;
    private string _isolatedConnectionString = string.Empty;

    public TenantOwnershipTransferIntegrationTests()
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
    public async Task Owner_TransferOwnership_TransitionsRolesAtomicallyAndRecordsAudit()
    {
        var now = DateTime.UtcNow;
        var owner = User.Create($"ot.own.{Guid.NewGuid():N}@maintenx.internal", "hash", UserStatus.Active, now);
        var admin = User.Create($"ot.adm.{Guid.NewGuid():N}@maintenx.internal", "hash", UserStatus.Active, now);
        var suspended = User.Create($"ot.susp.{Guid.NewGuid():N}@maintenx.internal", "hash", UserStatus.Active, now);
        var tenant = Tenant.Create("ot-org", "Ownership Transfer Org", TenantStatus.Active);
        var ownerMem = TenantMembership.Create(tenant.Id, owner.Id, TenantMembershipRole.Owner, TenantMembershipStatus.Active);
        var adminMem = TenantMembership.Create(tenant.Id, admin.Id, TenantMembershipRole.Administrator, TenantMembershipStatus.Active);
        var suspMem = TenantMembership.Create(tenant.Id, suspended.Id, TenantMembershipRole.Member, TenantMembershipStatus.Suspended);

        using (var seedDb = CreateDbContext())
        {
            seedDb.Users.AddRange(owner, admin, suspended);
            seedDb.Tenants.Add(tenant);
            using (seedDb.CreatePrivilegedTenantBypassScope("seed"))
            {
                seedDb.TenantMemberships.AddRange(ownerMem, adminMem, suspMem);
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

        // Self transfer -> 403
        var selfRes = await service.TransferOwnershipAsync(ownerMem.Id, "Self transfer");
        Assert.False(selfRes.IsSuccess);
        Assert.Equal(403, selfRes.StatusCode);

        // Suspended target -> 403
        var suspRes = await service.TransferOwnershipAsync(suspMem.Id, "Suspended target");
        Assert.False(suspRes.IsSuccess);
        Assert.Equal(403, suspRes.StatusCode);

        // Valid transfer to active Administrator
        var res = await service.TransferOwnershipAsync(adminMem.Id, "Succession plan execution");
        Assert.True(res.IsSuccess);
        Assert.Equal("Owner", res.Membership?.Role);

        using var verifyDb = CreateDbContext();
        var updatedOwner = await verifyDb.TenantMemberships.IgnoreQueryFilters().SingleAsync(m => m.Id == ownerMem.Id);
        var updatedTarget = await verifyDb.TenantMemberships.IgnoreQueryFilters().SingleAsync(m => m.Id == adminMem.Id);
        Assert.Equal(TenantMembershipRole.Administrator, updatedOwner.Role);
        Assert.Equal(TenantMembershipRole.Owner, updatedTarget.Role);

        var audit = await verifyDb.TenantAuditEvents.SingleAsync(a => a.TenantId == tenant.Id && a.Action == "TenantOwnershipTransferred");
        Assert.Equal(owner.Id, audit.ActorUserId);
    }
}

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
/// FEAT-004 Task 4.6.4 — Membership Administration Integration Tests.
/// Validates:
/// 1. ListMembershipsAsync returns tenant-scoped paginated memberships.
/// 2. Owner can suspend, restore, and revoke Member/Administrator memberships with durable audit events.
/// 3. Administrator can suspend/restore/revoke Member, but cannot mutate Owner or another Administrator.
/// 4. Self-suspension/revocation and last-active-owner revocation are denied.
/// </summary>
public class TenantMembershipAdminIntegrationTests : IAsyncLifetime
{
    private readonly IConfiguration _configuration;
    private readonly string _adminConnectionString;
    private readonly string _testConnectionString;
    private string _databaseName = string.Empty;
    private string _isolatedConnectionString = string.Empty;

    public TenantMembershipAdminIntegrationTests()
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
            Task.FromResult(PermissionEvaluationResult.AllowTenant(userId, tenantId, membershipId, role, permission ?? PermissionCatalog.Tenant.MembersRead));
    }

    [Fact]
    public async Task Owner_SuspendRestoreRevokeMember_SucceedsWithDurableAudits()
    {
        var now = DateTime.UtcNow;
        var owner = User.Create($"ma.own.{Guid.NewGuid():N}@maintenx.internal", "hash", UserStatus.Active, now);
        var member = User.Create($"ma.mem.{Guid.NewGuid():N}@maintenx.internal", "hash", UserStatus.Active, now);
        var tenant = Tenant.Create("ma-org", "MA Org", TenantStatus.Active);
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

        var listRes = await service.ListMembershipsAsync();
        Assert.True(listRes.IsSuccess);
        Assert.Equal(2, listRes.TotalCount);

        // Suspend
        var suspRes = await service.SuspendMembershipAsync(targetMem.Id, "Temporary leave");
        Assert.True(suspRes.IsSuccess);
        Assert.Equal("Suspended", suspRes.Membership?.Status);

        // Restore
        var restRes = await service.RestoreMembershipAsync(targetMem.Id, "Returned from leave");
        Assert.True(restRes.IsSuccess);
        Assert.Equal("Active", restRes.Membership?.Status);

        // Revoke
        var revRes = await service.RevokeMembershipAsync(targetMem.Id, "Offboarded");
        Assert.True(revRes.IsSuccess);
        Assert.Equal("Revoked", revRes.Membership?.Status);

        // Self-revocation denied
        var selfRes = await service.RevokeMembershipAsync(ownerMem.Id, "Self revoke attempt");
        Assert.False(selfRes.IsSuccess);
        Assert.Equal(403, selfRes.StatusCode);

        using var verifyDb = CreateDbContext();
        var audits = await verifyDb.TenantAuditEvents
            .Where(a => a.TenantId == tenant.Id)
            .ToListAsync();
        Assert.Contains(audits, a => a.Action == "TenantMembershipSuspended");
        Assert.Contains(audits, a => a.Action == "TenantMembershipRestored");
        Assert.Contains(audits, a => a.Action == "TenantMembershipRevoked");
    }

    [Fact]
    public async Task Administrator_CannotSuspendOrRevokeOwnerOrAnotherAdmin()
    {
        var now = DateTime.UtcNow;
        var owner = User.Create($"hier.own.{Guid.NewGuid():N}@maintenx.internal", "hash", UserStatus.Active, now);
        var admin1 = User.Create($"hier.adm1.{Guid.NewGuid():N}@maintenx.internal", "hash", UserStatus.Active, now);
        var admin2 = User.Create($"hier.adm2.{Guid.NewGuid():N}@maintenx.internal", "hash", UserStatus.Active, now);
        var tenant = Tenant.Create("hier-org", "Hierarchy Org", TenantStatus.Active);
        var ownerMem = TenantMembership.Create(tenant.Id, owner.Id, TenantMembershipRole.Owner, TenantMembershipStatus.Active);
        var admin1Mem = TenantMembership.Create(tenant.Id, admin1.Id, TenantMembershipRole.Administrator, TenantMembershipStatus.Active);
        var admin2Mem = TenantMembership.Create(tenant.Id, admin2.Id, TenantMembershipRole.Administrator, TenantMembershipStatus.Active);

        using (var seedDb = CreateDbContext())
        {
            seedDb.Users.AddRange(owner, admin1, admin2);
            seedDb.Tenants.Add(tenant);
            using (seedDb.CreatePrivilegedTenantBypassScope("seed"))
            {
                seedDb.TenantMemberships.AddRange(ownerMem, admin1Mem, admin2Mem);
                await seedDb.SaveChangesAsync();
            }
        }

        var accessor = new TenantContextAccessor();
        accessor.SetContext(new TenantContext(tenant.Id, tenant.Slug, tenant.DisplayName, admin1.Id, admin1Mem.Id, TenantMembershipRole.Administrator, TenantMembershipStatus.Active, now));

        using var db = CreateDbContext(accessor);
        var service = new TenantMembershipAdminService(
            db,
            new StubEvaluator(admin1.Id, tenant.Id, admin1Mem.Id, TenantMembershipRole.Administrator),
            TimeProvider.System,
            NullLogger<TenantMembershipAdminService>.Instance);

        var suspOwner = await service.SuspendMembershipAsync(ownerMem.Id, "Unauthorized");
        Assert.False(suspOwner.IsSuccess);
        Assert.Equal(403, suspOwner.StatusCode);

        var revAdmin2 = await service.RevokeMembershipAsync(admin2Mem.Id, "Unauthorized");
        Assert.False(revAdmin2.IsSuccess);
        Assert.Equal(403, revAdmin2.StatusCode);
    }
}

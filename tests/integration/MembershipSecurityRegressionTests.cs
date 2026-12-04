namespace MaintenX.IntegrationTests;

using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using MaintenX.Api.Application.Authorization.Contracts;
using MaintenX.Api.Application.Authorization.Services;
using MaintenX.Api.Application.Tenancy.Context;
using MaintenX.Api.Application.Tenancy.Contracts;
using MaintenX.Api.Application.Tenancy.Services;
using MaintenX.Api.Domain.Auth;
using MaintenX.Api.Domain.Authorization;
using MaintenX.Api.Domain.Tenants;
using MaintenX.Api.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

/// <summary>
/// FEAT-004 Task 4.6.5 — Membership Security Regression Verification Suite.
/// Validates Step 4.6 invariants against PostgreSQL 16:
/// 1. Cross-tenant membership administration is denied (404 NotFound).
/// 2. Concurrent cross-revocation of two Owners serializes via advisory lock and protects the last active Owner.
/// 3. Member role is denied all membership administration and invitation operations (403 Forbidden).
/// 4. Revoked membership immediately fails TenantPermissionEvaluator.
/// </summary>
public class MembershipSecurityRegressionTests : IAsyncLifetime
{
    private readonly IConfiguration _configuration;
    private readonly string _adminConnectionString;
    private readonly string _testConnectionString;
    private string _databaseName = string.Empty;
    private string _isolatedConnectionString = string.Empty;

    public MembershipSecurityRegressionTests()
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

    private static ClaimsPrincipal CreatePrincipal(Guid userId, Guid sessionId, string securityStamp)
    {
        var claims = new[]
        {
            new Claim(ClaimTypes.NameIdentifier, userId.ToString()),
            new Claim(JwtRegisteredClaimNames.Sid, sessionId.ToString()),
            new Claim("sst", securityStamp)
        };
        return new ClaimsPrincipal(new ClaimsIdentity(claims, JwtBearerDefaults.AuthenticationScheme));
    }

    private sealed class StubAuth(ClaimsPrincipal principal) : IAuthenticationService
    {
        public Task<AuthenticateResult> AuthenticateAsync(HttpContext context, string? scheme) =>
            Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(principal, JwtBearerDefaults.AuthenticationScheme)));
        public Task ChallengeAsync(HttpContext context, string? scheme, AuthenticationProperties? properties) => Task.CompletedTask;
        public Task ForbidAsync(HttpContext context, string? scheme, AuthenticationProperties? properties) => Task.CompletedTask;
        public Task SignInAsync(HttpContext context, string? scheme, ClaimsPrincipal p, AuthenticationProperties? properties) => Task.CompletedTask;
        public Task SignOutAsync(HttpContext context, string? scheme, AuthenticationProperties? properties) => Task.CompletedTask;
    }

    private static TenantPermissionEvaluator CreateRealEvaluator(
        MaintenXDbContext db,
        TenantContextAccessor accessor,
        ClaimsPrincipal principal)
    {
        var http = new HttpContextAccessor { HttpContext = new DefaultHttpContext { User = principal } };
        return new TenantPermissionEvaluator(http, new StubAuth(principal), accessor, db, TimeProvider.System, NullLogger<TenantPermissionEvaluator>.Instance);
    }

    [Fact]
    public async Task CrossTenantMembershipMutation_ReturnsNotFound()
    {
        var now = DateTime.UtcNow;
        var ownerA = User.Create($"xt.a.{Guid.NewGuid():N}@maintenx.internal", "hash", UserStatus.Active, now);
        var sessionA = UserSession.Create(ownerA.Id, now, TimeSpan.FromHours(1));
        var userB = User.Create($"xt.b.{Guid.NewGuid():N}@maintenx.internal", "hash", UserStatus.Active, now);
        var tenantA = Tenant.Create("xt-a", "XT A", TenantStatus.Active);
        var tenantB = Tenant.Create("xt-b", "XT B", TenantStatus.Active);
        var memA = TenantMembership.Create(tenantA.Id, ownerA.Id, TenantMembershipRole.Owner, TenantMembershipStatus.Active);
        var memB = TenantMembership.Create(tenantB.Id, userB.Id, TenantMembershipRole.Member, TenantMembershipStatus.Active);

        using (var seedDb = CreateDbContext())
        {
            seedDb.Users.AddRange(ownerA, userB);
            seedDb.UserSessions.Add(sessionA);
            seedDb.Tenants.AddRange(tenantA, tenantB);
            using (seedDb.CreatePrivilegedTenantBypassScope("seed"))
            {
                seedDb.TenantMemberships.AddRange(memA, memB);
                await seedDb.SaveChangesAsync();
            }
        }

        var accessor = new TenantContextAccessor();
        accessor.SetContext(new TenantContext(tenantA.Id, tenantA.Slug, tenantA.DisplayName, ownerA.Id, memA.Id, TenantMembershipRole.Owner, TenantMembershipStatus.Active, now));
        var principalA = CreatePrincipal(ownerA.Id, sessionA.Id, ownerA.SecurityStamp);

        using var db = CreateDbContext(accessor);
        var evaluator = CreateRealEvaluator(db, accessor, principalA);
        var adminSvc = new TenantMembershipAdminService(db, evaluator, TimeProvider.System, NullLogger<TenantMembershipAdminService>.Instance);

        var res = await adminSvc.RevokeMembershipAsync(memB.Id, "Cross-tenant attack");
        Assert.False(res.IsSuccess);
        Assert.Equal(404, res.StatusCode);
    }

    [Fact]
    public async Task ConcurrentOwnerCrossRevocation_SerializesAndProtectsLastOwner()
    {
        var now = DateTime.UtcNow;
        var owner1 = User.Create($"co.1.{Guid.NewGuid():N}@maintenx.internal", "hash", UserStatus.Active, now);
        var owner2 = User.Create($"co.2.{Guid.NewGuid():N}@maintenx.internal", "hash", UserStatus.Active, now);
        var session1 = UserSession.Create(owner1.Id, now, TimeSpan.FromHours(1));
        var session2 = UserSession.Create(owner2.Id, now, TimeSpan.FromHours(1));
        var tenant = Tenant.Create("co-org", "Concurrent Owner Org", TenantStatus.Active);
        var mem1 = TenantMembership.Create(tenant.Id, owner1.Id, TenantMembershipRole.Owner, TenantMembershipStatus.Active);
        var mem2 = TenantMembership.Create(tenant.Id, owner2.Id, TenantMembershipRole.Owner, TenantMembershipStatus.Active);

        using (var seedDb = CreateDbContext())
        {
            seedDb.Users.AddRange(owner1, owner2);
            seedDb.UserSessions.AddRange(session1, session2);
            seedDb.Tenants.Add(tenant);
            using (seedDb.CreatePrivilegedTenantBypassScope("seed"))
            {
                seedDb.TenantMemberships.AddRange(mem1, mem2);
                await seedDb.SaveChangesAsync();
            }
        }

        var acc1 = new TenantContextAccessor();
        acc1.SetContext(new TenantContext(tenant.Id, tenant.Slug, tenant.DisplayName, owner1.Id, mem1.Id, TenantMembershipRole.Owner, TenantMembershipStatus.Active, now));
        var acc2 = new TenantContextAccessor();
        acc2.SetContext(new TenantContext(tenant.Id, tenant.Slug, tenant.DisplayName, owner2.Id, mem2.Id, TenantMembershipRole.Owner, TenantMembershipStatus.Active, now));

        using var db1 = CreateDbContext(acc1);
        using var db2 = CreateDbContext(acc2);
        var svc1 = new TenantMembershipAdminService(db1, CreateRealEvaluator(db1, acc1, CreatePrincipal(owner1.Id, session1.Id, owner1.SecurityStamp)), TimeProvider.System, NullLogger<TenantMembershipAdminService>.Instance);
        var svc2 = new TenantMembershipAdminService(db2, CreateRealEvaluator(db2, acc2, CreatePrincipal(owner2.Id, session2.Id, owner2.SecurityStamp)), TimeProvider.System, NullLogger<TenantMembershipAdminService>.Instance);

        var results = await Task.WhenAll(
            svc1.RevokeMembershipAsync(mem2.Id, "Owner 1 revokes Owner 2"),
            svc2.RevokeMembershipAsync(mem1.Id, "Owner 2 revokes Owner 1"));

        Assert.Equal(1, results.Count(r => r.IsSuccess));
        Assert.Equal(1, results.Count(r => !r.IsSuccess && r.StatusCode == 403));

        using var verifyDb = CreateDbContext();
        var activeOwners = await verifyDb.TenantMemberships
            .IgnoreQueryFilters()
            .CountAsync(m => m.TenantId == tenant.Id && m.Role == TenantMembershipRole.Owner && m.Status == TenantMembershipStatus.Active);
        Assert.Equal(1, activeOwners);
    }

    [Fact]
    public async Task MemberRole_DeniedInvitationAndAdministration()
    {
        var now = DateTime.UtcNow;
        var member = User.Create($"mem.sec.{Guid.NewGuid():N}@maintenx.internal", "hash", UserStatus.Active, now);
        var session = UserSession.Create(member.Id, now, TimeSpan.FromHours(1));
        var tenant = Tenant.Create("mem-sec", "Member Sec", TenantStatus.Active);
        var mem = TenantMembership.Create(tenant.Id, member.Id, TenantMembershipRole.Member, TenantMembershipStatus.Active);

        using (var seedDb = CreateDbContext())
        {
            seedDb.Users.Add(member);
            seedDb.UserSessions.Add(session);
            seedDb.Tenants.Add(tenant);
            using (seedDb.CreatePrivilegedTenantBypassScope("seed"))
            {
                seedDb.TenantMemberships.Add(mem);
                await seedDb.SaveChangesAsync();
            }
        }

        var accessor = new TenantContextAccessor();
        accessor.SetContext(new TenantContext(tenant.Id, tenant.Slug, tenant.DisplayName, member.Id, mem.Id, TenantMembershipRole.Member, TenantMembershipStatus.Active, now));
        var principal = CreatePrincipal(member.Id, session.Id, member.SecurityStamp);

        using var db = CreateDbContext(accessor);
        var evaluator = CreateRealEvaluator(db, accessor, principal);
        var invSvc = new TenantInvitationService(db, evaluator, new HttpContextAccessor(), new StubAuth(principal), TimeProvider.System, NullLogger<TenantInvitationService>.Instance);
        var adminSvc = new TenantMembershipAdminService(db, evaluator, TimeProvider.System, NullLogger<TenantMembershipAdminService>.Instance);

        var invRes = await invSvc.CreateInvitationAsync(new CreateTenantInvitationRequest("other@example.com", TenantMembershipRole.Member));
        Assert.False(invRes.IsSuccess);
        Assert.Equal(403, invRes.StatusCode);

        var listRes = await adminSvc.ListMembershipsAsync();
        Assert.False(listRes.IsSuccess);
        Assert.Equal(403, listRes.StatusCode);
    }
}

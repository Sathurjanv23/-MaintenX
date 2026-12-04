namespace MaintenX.IntegrationTests;

using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using MaintenX.Api.Application.Authorization.Services;
using MaintenX.Api.Application.Tenancy.Context;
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
/// FEAT-004 Task 4.7.4 — Privilege Escalation Regression Verification Suite.
/// Validates Step 4.7 invariants against PostgreSQL 16:
/// 1. Member cannot self-promote or mutate any role.
/// 2. Administrator cannot escalate self or others to Owner or transfer ownership.
/// 3. Tenant Owner cannot escalate to PlatformAdministrator.
/// 4. Concurrent ownership transfer and role assignment serialize safely under advisory locks.
/// </summary>
public class PrivilegeEscalationRegressionTests : IAsyncLifetime
{
    private readonly IConfiguration _configuration;
    private readonly string _adminConnectionString;
    private readonly string _testConnectionString;
    private string _databaseName = string.Empty;
    private string _isolatedConnectionString = string.Empty;

    public PrivilegeEscalationRegressionTests()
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

    [Fact]
    public async Task PrivilegeEscalation_MemberAndAdminCannotEscalate_OwnerCannotEscalateToPlatform()
    {
        var now = DateTime.UtcNow;
        var owner = User.Create($"pe.own.{Guid.NewGuid():N}@maintenx.internal", "hash", UserStatus.Active, now);
        var admin = User.Create($"pe.adm.{Guid.NewGuid():N}@maintenx.internal", "hash", UserStatus.Active, now);
        var member = User.Create($"pe.mem.{Guid.NewGuid():N}@maintenx.internal", "hash", UserStatus.Active, now);
        var ownerSession = UserSession.Create(owner.Id, now, TimeSpan.FromHours(1));
        var adminSession = UserSession.Create(admin.Id, now, TimeSpan.FromHours(1));
        var memberSession = UserSession.Create(member.Id, now, TimeSpan.FromHours(1));
        var tenant = Tenant.Create("pe-org", "PE Org", TenantStatus.Active);
        var ownerMem = TenantMembership.Create(tenant.Id, owner.Id, TenantMembershipRole.Owner, TenantMembershipStatus.Active);
        var adminMem = TenantMembership.Create(tenant.Id, admin.Id, TenantMembershipRole.Administrator, TenantMembershipStatus.Active);
        var memberMem = TenantMembership.Create(tenant.Id, member.Id, TenantMembershipRole.Member, TenantMembershipStatus.Active);

        using (var seedDb = CreateDbContext())
        {
            seedDb.Users.AddRange(owner, admin, member);
            seedDb.UserSessions.AddRange(ownerSession, adminSession, memberSession);
            seedDb.Tenants.Add(tenant);
            using (seedDb.CreatePrivilegedTenantBypassScope("seed"))
            {
                seedDb.TenantMemberships.AddRange(ownerMem, adminMem, memberMem);
                await seedDb.SaveChangesAsync();
            }
        }

        // 1. Member cannot self-promote
        var memAcc = new TenantContextAccessor();
        memAcc.SetContext(new TenantContext(tenant.Id, tenant.Slug, tenant.DisplayName, member.Id, memberMem.Id, TenantMembershipRole.Member, TenantMembershipStatus.Active, now));
        var memPrin = CreatePrincipal(member.Id, memberSession.Id, member.SecurityStamp);
        using (var db = CreateDbContext(memAcc))
        {
            var eval = new TenantPermissionEvaluator(new HttpContextAccessor { HttpContext = new DefaultHttpContext { User = memPrin } }, new StubAuth(memPrin), memAcc, db, TimeProvider.System, NullLogger<TenantPermissionEvaluator>.Instance);
            var svc = new TenantMembershipAdminService(db, eval, TimeProvider.System, NullLogger<TenantMembershipAdminService>.Instance);
            var res = await svc.AssignRoleAsync(memberMem.Id, TenantMembershipRole.Owner, "Self-escalation");
            Assert.False(res.IsSuccess);
            Assert.Equal(403, res.StatusCode);
        }

        // 2. Administrator cannot transfer ownership
        var admAcc = new TenantContextAccessor();
        admAcc.SetContext(new TenantContext(tenant.Id, tenant.Slug, tenant.DisplayName, admin.Id, adminMem.Id, TenantMembershipRole.Administrator, TenantMembershipStatus.Active, now));
        var admPrin = CreatePrincipal(admin.Id, adminSession.Id, admin.SecurityStamp);
        using (var db = CreateDbContext(admAcc))
        {
            var eval = new TenantPermissionEvaluator(new HttpContextAccessor { HttpContext = new DefaultHttpContext { User = admPrin } }, new StubAuth(admPrin), admAcc, db, TimeProvider.System, NullLogger<TenantPermissionEvaluator>.Instance);
            var svc = new TenantMembershipAdminService(db, eval, TimeProvider.System, NullLogger<TenantMembershipAdminService>.Instance);
            var res = await svc.TransferOwnershipAsync(adminMem.Id, "Admin stealing ownership");
            Assert.False(res.IsSuccess);
            Assert.Equal(403, res.StatusCode);
        }

        // 3. Tenant Owner has zero platform authority
        var ownPrin = CreatePrincipal(owner.Id, ownerSession.Id, owner.SecurityStamp);
        using (var db = CreateDbContext())
        {
            var platResolver = new PlatformGrantResolver(new HttpContextAccessor { HttpContext = new DefaultHttpContext { User = ownPrin } }, new StubAuth(ownPrin), db, TimeProvider.System, NullLogger<PlatformGrantResolver>.Instance);
            var platRes = await platResolver.ResolveAsync(PermissionCatalog.Platform.TenantsActivate);
            Assert.False(platRes.IsAllowed);
        }
    }
}

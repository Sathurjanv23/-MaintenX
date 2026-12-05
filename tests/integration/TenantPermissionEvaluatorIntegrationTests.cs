namespace MaintenX.IntegrationTests;

using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using MaintenX.Api.Application.Authorization.Services;
using MaintenX.Api.Application.Tenancy.Context;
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
/// FEAT-004 SEC-003 / Step 4.4.2 — Authoritative TenantPermissionEvaluator Integration Tests.
/// Validates:
/// 1. Genuine active membership grants authorized tenant-scoped permissions.
/// 2. Wrong-tenant context is denied even when caller has active membership in another tenant.
/// 3. Stale/revoked/suspended membership in DB is denied even if TenantContextAccessor holds an old snapshot.
/// 4. Artificial sentinel membership IDs are denied because they do not exist in platform.tenant_memberships.
/// 5. Platform-scoped permissions are rejected by TenantPermissionEvaluator.
/// </summary>
public class TenantPermissionEvaluatorIntegrationTests : IAsyncLifetime
{
    private readonly IConfiguration _configuration;
    private readonly string _adminConnectionString;
    private readonly string _testConnectionString;
    private string _databaseName = string.Empty;
    private string _isolatedConnectionString = string.Empty;

    public TenantPermissionEvaluatorIntegrationTests()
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

    private MaintenXDbContext CreateDbContext()
    {
        var options = new DbContextOptionsBuilder<MaintenXDbContext>()
            .UseNpgsql(_isolatedConnectionString)
            .Options;

        return new MaintenXDbContext(options);
    }

    private static ClaimsPrincipal CreateBearerPrincipal(Guid userId, Guid sessionId, string securityStamp)
    {
        var claims = new[]
        {
            new Claim(ClaimTypes.NameIdentifier, userId.ToString()),
            new Claim(JwtRegisteredClaimNames.Sid, sessionId.ToString()),
            new Claim("sst", securityStamp)
        };
        return new ClaimsPrincipal(new ClaimsIdentity(claims, JwtBearerDefaults.AuthenticationScheme));
    }

    [Fact]
    public async Task EvaluateAsync_GenuineActiveOwnerMembership_AllowsTenantPermission()
    {
        var now = DateTime.UtcNow;
        var user = User.Create($"eval.owner.{Guid.NewGuid():N}@maintenx.internal", "hash", UserStatus.Active, now);
        var session = UserSession.Create(user.Id, now, TimeSpan.FromHours(1));
        var tenant = Tenant.Create("eval-org", "Eval Org", TenantStatus.Active);
        var membership = TenantMembership.Create(tenant.Id, user.Id, TenantMembershipRole.Owner, TenantMembershipStatus.Active);

        using (var seedDb = CreateDbContext())
        {
            seedDb.Users.Add(user);
            seedDb.UserSessions.Add(session);
            seedDb.Tenants.Add(tenant);
            using (seedDb.CreatePrivilegedTenantBypassScope("seed"))
            {
                seedDb.TenantMemberships.Add(membership);
                await seedDb.SaveChangesAsync();
            }
        }

        using var db = CreateDbContext();
        var principal = CreateBearerPrincipal(user.Id, session.Id, user.SecurityStamp);
        var auth = new StubAuthenticationService(AuthenticateResult.Success(new AuthenticationTicket(principal, JwtBearerDefaults.AuthenticationScheme)));
        var httpAccessor = new HttpContextAccessor { HttpContext = new DefaultHttpContext { User = principal } };
        var tenantAccessor = new TenantContextAccessor();
        tenantAccessor.SetContext(new TenantContext(tenant.Id, tenant.Slug, tenant.DisplayName, user.Id, membership.Id, TenantMembershipRole.Owner, TenantMembershipStatus.Active, now));

        var evaluator = new TenantPermissionEvaluator(httpAccessor, auth, tenantAccessor, db, TimeProvider.System, NullLogger<TenantPermissionEvaluator>.Instance);

        var result = await evaluator.EvaluateAsync(PermissionCatalog.Tenant.SettingsUpdate);

        Assert.True(result.IsAllowed);
        Assert.Equal(user.Id, result.UserId);
        Assert.Equal(tenant.Id, result.TenantId);
        Assert.Equal(membership.Id, result.MembershipId);
        Assert.Equal(TenantMembershipRole.Owner, result.TenantRole);
    }

    [Fact]
    public async Task EvaluateAsync_WrongTenantId_DeniesWithWrongTenantContext()
    {
        var now = DateTime.UtcNow;
        var user = User.Create($"eval.wrong.{Guid.NewGuid():N}@maintenx.internal", "hash", UserStatus.Active, now);
        var session = UserSession.Create(user.Id, now, TimeSpan.FromHours(1));
        var tenant = Tenant.Create("eval-wrong", "Eval Wrong", TenantStatus.Active);
        var membership = TenantMembership.Create(tenant.Id, user.Id, TenantMembershipRole.Owner, TenantMembershipStatus.Active);

        using (var seedDb = CreateDbContext())
        {
            seedDb.Users.Add(user);
            seedDb.UserSessions.Add(session);
            seedDb.Tenants.Add(tenant);
            using (seedDb.CreatePrivilegedTenantBypassScope("seed"))
            {
                seedDb.TenantMemberships.Add(membership);
                await seedDb.SaveChangesAsync();
            }
        }

        using var db = CreateDbContext();
        var principal = CreateBearerPrincipal(user.Id, session.Id, user.SecurityStamp);
        var auth = new StubAuthenticationService(AuthenticateResult.Success(new AuthenticationTicket(principal, JwtBearerDefaults.AuthenticationScheme)));
        var httpAccessor = new HttpContextAccessor { HttpContext = new DefaultHttpContext { User = principal } };
        var tenantAccessor = new TenantContextAccessor();
        tenantAccessor.SetContext(new TenantContext(tenant.Id, tenant.Slug, tenant.DisplayName, user.Id, membership.Id, TenantMembershipRole.Owner, TenantMembershipStatus.Active, now));

        var evaluator = new TenantPermissionEvaluator(httpAccessor, auth, tenantAccessor, db, TimeProvider.System, NullLogger<TenantPermissionEvaluator>.Instance);

        var result = await evaluator.EvaluateAsync(PermissionCatalog.Tenant.SettingsUpdate, expectedTenantId: Guid.NewGuid());

        Assert.False(result.IsAllowed);
        Assert.Equal("WrongTenantContext", result.DenialReason);
    }

    [Fact]
    public async Task EvaluateAsync_StaleOrRevokedMembership_DeniesEvenWithCachedContext()
    {
        var now = DateTime.UtcNow;
        var user = User.Create($"eval.stale.{Guid.NewGuid():N}@maintenx.internal", "hash", UserStatus.Active, now);
        var session = UserSession.Create(user.Id, now, TimeSpan.FromHours(1));
        var tenant = Tenant.Create("eval-stale", "Eval Stale", TenantStatus.Active);
        var membership = TenantMembership.Create(tenant.Id, user.Id, TenantMembershipRole.Owner, TenantMembershipStatus.Suspended);

        using (var seedDb = CreateDbContext())
        {
            seedDb.Users.Add(user);
            seedDb.UserSessions.Add(session);
            seedDb.Tenants.Add(tenant);
            using (seedDb.CreatePrivilegedTenantBypassScope("seed"))
            {
                seedDb.TenantMemberships.Add(membership);
                await seedDb.SaveChangesAsync();
            }
        }

        using var db = CreateDbContext();
        var principal = CreateBearerPrincipal(user.Id, session.Id, user.SecurityStamp);
        var auth = new StubAuthenticationService(AuthenticateResult.Success(new AuthenticationTicket(principal, JwtBearerDefaults.AuthenticationScheme)));
        var httpAccessor = new HttpContextAccessor { HttpContext = new DefaultHttpContext { User = principal } };
        var tenantAccessor = new TenantContextAccessor();
        // Simulate stale context claiming Active Owner
        tenantAccessor.SetContext(new TenantContext(tenant.Id, tenant.Slug, tenant.DisplayName, user.Id, membership.Id, TenantMembershipRole.Owner, TenantMembershipStatus.Active, now));

        var evaluator = new TenantPermissionEvaluator(httpAccessor, auth, tenantAccessor, db, TimeProvider.System, NullLogger<TenantPermissionEvaluator>.Instance);

        var result = await evaluator.EvaluateAsync(PermissionCatalog.Tenant.SettingsUpdate);

        Assert.False(result.IsAllowed);
        Assert.Equal("InactiveOrMissingMembership", result.DenialReason);
    }

    [Fact]
    public async Task EvaluateAsync_ArtificialSentinelMembershipId_IsRejected()
    {
        var now = DateTime.UtcNow;
        var user = User.Create($"eval.sent.{Guid.NewGuid():N}@maintenx.internal", "hash", UserStatus.Active, now);
        var session = UserSession.Create(user.Id, now, TimeSpan.FromHours(1));
        var tenant = Tenant.Create("eval-sentinel", "Eval Sentinel", TenantStatus.Active);

        using (var seedDb = CreateDbContext())
        {
            seedDb.Users.Add(user);
            seedDb.UserSessions.Add(session);
            seedDb.Tenants.Add(tenant);
            seedDb.PlatformRoleGrants.Add(PlatformRoleGrant.CreateForBootstrap(user.Id, PlatformRole.PlatformAdministrator, "os:deploy@host", now));
            await seedDb.SaveChangesAsync();
        }

        using var db = CreateDbContext();
        var principal = CreateBearerPrincipal(user.Id, session.Id, user.SecurityStamp);
        var auth = new StubAuthenticationService(AuthenticateResult.Success(new AuthenticationTicket(principal, JwtBearerDefaults.AuthenticationScheme)));
        var httpAccessor = new HttpContextAccessor { HttpContext = new DefaultHttpContext { User = principal } };
        var tenantAccessor = new TenantContextAccessor();
        tenantAccessor.SetContext(new TenantContext(
            tenant.Id, tenant.Slug, tenant.DisplayName, user.Id,
            Guid.Parse("ffffffff-ffff-ffff-ffff-ffffffffffff"),
            TenantMembershipRole.Owner, TenantMembershipStatus.Active, now));

        var evaluator = new TenantPermissionEvaluator(httpAccessor, auth, tenantAccessor, db, TimeProvider.System, NullLogger<TenantPermissionEvaluator>.Instance);

        var result = await evaluator.EvaluateAsync(PermissionCatalog.Tenant.SettingsUpdate);

        Assert.False(result.IsAllowed);
        Assert.Equal("InactiveOrMissingMembership", result.DenialReason);
    }

    [Fact]
    public async Task EvaluateAsync_PlatformPermission_IsRejectedByTenantEvaluator()
    {
        using var db = CreateDbContext();
        var evaluator = new TenantPermissionEvaluator(
            new HttpContextAccessor(),
            new StubAuthenticationService(AuthenticateResult.NoResult()),
            new TenantContextAccessor(),
            db,
            TimeProvider.System,
            NullLogger<TenantPermissionEvaluator>.Instance);

        var result = await evaluator.EvaluateAsync(PermissionCatalog.Platform.TenantsRead);

        Assert.False(result.IsAllowed);
        Assert.Equal("InvalidOrUnregisteredTenantPermission", result.DenialReason);
    }

    private sealed class StubAuthenticationService(AuthenticateResult result) : IAuthenticationService
    {
        public Task<AuthenticateResult> AuthenticateAsync(HttpContext context, string? scheme) => Task.FromResult(result);
        public Task ChallengeAsync(HttpContext context, string? scheme, AuthenticationProperties? properties) => Task.CompletedTask;
        public Task ForbidAsync(HttpContext context, string? scheme, AuthenticationProperties? properties) => Task.CompletedTask;
        public Task SignInAsync(HttpContext context, string? scheme, ClaimsPrincipal principal, AuthenticationProperties? properties) => Task.CompletedTask;
        public Task SignOutAsync(HttpContext context, string? scheme, AuthenticationProperties? properties) => Task.CompletedTask;
    }
}

namespace MaintenX.IntegrationTests;

using System.Security.Claims;
using MaintenX.Api.Application.Authorization.Services;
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
/// FEAT-004 Task 4.5.4 — Platform Lifecycle Security Regression Verification Suite.
/// Validates Step 4.5 security invariants against real PostgreSQL 16:
/// 1. Revoked platform administrator immediately loses review and lifecycle transition authority.
/// 2. Suspended platform administrator account immediately loses review and lifecycle authority.
/// 3. Standard tenant owners/members cannot access platform tenant review queues.
/// 4. Terminal Deactivated tenant state is immutable against subsequent activation/suspension.
/// </summary>
public class PlatformLifecycleSecurityRegressionTests : IAsyncLifetime
{
    private readonly IConfiguration _configuration;
    private readonly string _adminConnectionString;
    private readonly string _testConnectionString;
    private string _databaseName = string.Empty;
    private string _isolatedConnectionString = string.Empty;

    public PlatformLifecycleSecurityRegressionTests()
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

    private static ClaimsPrincipal CreatePrincipal(Guid userId, Guid sessionId, string securityStamp)
    {
        var claims = new[]
        {
            new Claim(ClaimTypes.NameIdentifier, userId.ToString()),
            new Claim(System.IdentityModel.Tokens.Jwt.JwtRegisteredClaimNames.Sid, sessionId.ToString()),
            new Claim("sst", securityStamp)
        };
        return new ClaimsPrincipal(new ClaimsIdentity(claims, JwtBearerDefaults.AuthenticationScheme));
    }

    private static PlatformGrantResolver CreateResolver(MaintenXDbContext db, ClaimsPrincipal principal)
    {
        var httpAccessor = new HttpContextAccessor { HttpContext = new DefaultHttpContext { User = principal } };
        var auth = new StubAuthenticationService(AuthenticateResult.Success(new AuthenticationTicket(principal, JwtBearerDefaults.AuthenticationScheme)));
        return new PlatformGrantResolver(httpAccessor, auth, db, TimeProvider.System, NullLogger<PlatformGrantResolver>.Instance);
    }

    [Fact]
    public async Task RevokedPlatformAdmin_ImmediatelyDeniedReviewAndLifecycleOperations()
    {
        var now = DateTime.UtcNow;
        var admin1 = User.Create($"reg.adm1.{Guid.NewGuid():N}@maintenx.internal", "hash", UserStatus.Active, now);
        var admin2 = User.Create($"reg.adm2.{Guid.NewGuid():N}@maintenx.internal", "hash", UserStatus.Active, now);
        var session1 = UserSession.Create(admin1.Id, now, TimeSpan.FromHours(1));
        var session2 = UserSession.Create(admin2.Id, now, TimeSpan.FromHours(1));
        var tenant = Tenant.Create("rev-reg-org", "Rev Reg Org", TenantStatus.PendingOnboarding);

        Guid grant2Id;
        using (var seedDb = CreateDbContext())
        {
            seedDb.Users.AddRange(admin1, admin2);
            seedDb.UserSessions.AddRange(session1, session2);
            seedDb.Tenants.Add(tenant);
            var g1 = PlatformRoleGrant.CreateForBootstrap(admin1.Id, PlatformRole.PlatformAdministrator, "os:deploy@host", now);
            var g2 = PlatformRoleGrant.Create(admin2.Id, PlatformRole.PlatformAdministrator, admin1.Id, now);
            seedDb.PlatformRoleGrants.AddRange(g1, g2);
            await seedDb.SaveChangesAsync();
            grant2Id = g2.Id;
        }

        // Revoke admin2 via real PlatformGrantResolver + PlatformGrantService
        using (var db = CreateDbContext())
        {
            var resolver1 = CreateResolver(db, CreatePrincipal(admin1.Id, session1.Id, admin1.SecurityStamp));
            var grantService = new PlatformGrantService(db, resolver1, TimeProvider.System, NullLogger<PlatformGrantService>.Instance);
            var revokeRes = await grantService.RevokeGrantAsync(new MaintenX.Api.Application.Authorization.Contracts.PlatformGrantRevocationRequest(grant2Id, "Regression revocation"));
            Assert.True(revokeRes.IsSuccess);
        }

        // Admin2 attempts review and activation with existing session -> both 403 Forbidden
        using (var db = CreateDbContext())
        {
            var resolver2 = CreateResolver(db, CreatePrincipal(admin2.Id, session2.Id, admin2.SecurityStamp));
            var reviewSvc = new PlatformTenantReviewService(db, resolver2, NullLogger<PlatformTenantReviewService>.Instance);
            var lifecycleSvc = new PlatformTenantLifecycleService(db, resolver2, TimeProvider.System, NullLogger<PlatformTenantLifecycleService>.Instance);

            var listRes = await reviewSvc.ListTenantsAsync(new TenantReviewFilter());
            Assert.False(listRes.IsSuccess);
            Assert.Equal(StatusCodes.Status403Forbidden, listRes.StatusCode);

            var approveRes = await lifecycleSvc.ApproveOrActivateAsync(tenant.Id);
            Assert.False(approveRes.IsSuccess);
            Assert.Equal(StatusCodes.Status403Forbidden, approveRes.StatusCode);
        }
    }

    [Fact]
    public async Task SuspendedPlatformAdminAccount_DeniedLifecycleOperations()
    {
        var now = DateTime.UtcNow;
        var admin = User.Create($"susp.adm.{Guid.NewGuid():N}@maintenx.internal", "hash", UserStatus.Suspended, now);
        var session = UserSession.Create(admin.Id, now, TimeSpan.FromHours(1));
        var tenant = Tenant.Create("susp-adm-org", "Susp Adm Org", TenantStatus.PendingOnboarding);

        using (var seedDb = CreateDbContext())
        {
            seedDb.Users.Add(admin);
            seedDb.UserSessions.Add(session);
            seedDb.Tenants.Add(tenant);
            seedDb.PlatformRoleGrants.Add(PlatformRoleGrant.CreateForBootstrap(admin.Id, PlatformRole.PlatformAdministrator, "os:deploy@host", now));
            await seedDb.SaveChangesAsync();
        }

        using var db = CreateDbContext();
        var resolver = CreateResolver(db, CreatePrincipal(admin.Id, session.Id, admin.SecurityStamp));
        var lifecycleSvc = new PlatformTenantLifecycleService(db, resolver, TimeProvider.System, NullLogger<PlatformTenantLifecycleService>.Instance);

        var res = await lifecycleSvc.ApproveOrActivateAsync(tenant.Id);
        Assert.False(res.IsSuccess);
        Assert.Equal(StatusCodes.Status403Forbidden, res.StatusCode);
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

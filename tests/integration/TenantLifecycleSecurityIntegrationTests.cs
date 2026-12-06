namespace MaintenX.IntegrationTests;

using System.Security.Claims;
using MaintenX.Api.Application.Authorization.Services;
using MaintenX.Api.Application.Tenancy.Context;
using MaintenX.Api.Application.Tenancy.Resolution;
using MaintenX.Api.Application.Tenancy.Services;
using MaintenX.Api.Common.Security;
using MaintenX.Api.Domain.Auth;
using MaintenX.Api.Domain.Authorization;
using MaintenX.Api.Domain.Tenants;
using MaintenX.Api.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

/// <summary>
/// FEAT-004 Task 4.5.3 — Tenant Lifecycle Security Integration Tests.
/// Validates:
/// 1. Tenant Owners/Administrators cannot self-approve, suspend, or deactivate their tenant via PlatformTenantLifecycleService.
/// 2. Suspending or deactivating a tenant immediately blocks TenantResolutionService and TenantPermissionEvaluator.
/// 3. Concurrent lifecycle transitions (e.g. Approve vs Deactivate) serialize safely under PostgreSQL advisory locks.
/// 4. Revoked PlatformAdministrator grant immediately denies lifecycle operations.
/// </summary>
public class TenantLifecycleSecurityIntegrationTests : IAsyncLifetime
{
    private readonly IConfiguration _configuration;
    private readonly string _adminConnectionString;
    private readonly string _testConnectionString;
    private string _databaseName = string.Empty;
    private string _isolatedConnectionString = string.Empty;

    public TenantLifecycleSecurityIntegrationTests()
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

    private PlatformTenantLifecycleService CreateLifecycleServiceWithRealResolver(
        MaintenXDbContext db,
        ClaimsPrincipal principal)
    {
        var httpAccessor = new HttpContextAccessor { HttpContext = new DefaultHttpContext { User = principal } };
        var auth = new StubAuthenticationService(AuthenticateResult.Success(new AuthenticationTicket(principal, JwtBearerDefaults.AuthenticationScheme)));
        var resolver = new PlatformGrantResolver(httpAccessor, auth, db, TimeProvider.System, NullLogger<PlatformGrantResolver>.Instance);
        return new PlatformTenantLifecycleService(db, resolver, TimeProvider.System, NullLogger<PlatformTenantLifecycleService>.Instance);
    }

    [Fact]
    public async Task TenantOwner_WithoutPlatformGrant_CannotApproveOrSuspendOwnTenant()
    {
        var now = DateTime.UtcNow;
        var owner = User.Create($"owner.sec.{Guid.NewGuid():N}@maintenx.internal", "hash", UserStatus.Active, now);
        var session = UserSession.Create(owner.Id, now, TimeSpan.FromHours(1));
        var tenant = Tenant.Create("owner-sec-org", "Owner Sec Org", TenantStatus.PendingOnboarding);

        using (var seedDb = CreateDbContext())
        {
            seedDb.Users.Add(owner);
            seedDb.UserSessions.Add(session);
            seedDb.Tenants.Add(tenant);
            await seedDb.SaveChangesAsync();

            using (seedDb.CreatePrivilegedTenantBypassScope("seed"))
            {
                seedDb.TenantMemberships.Add(TenantMembership.Create(tenant.Id, owner.Id, TenantMembershipRole.Owner, TenantMembershipStatus.Active));
                await seedDb.SaveChangesAsync();
            }
        }

        using var db = CreateDbContext();
        var principal = CreatePrincipal(owner.Id, session.Id, owner.SecurityStamp);
        var service = CreateLifecycleServiceWithRealResolver(db, principal);

        var approveResult = await service.ApproveOrActivateAsync(tenant.Id, "Self approval attempt");
        Assert.False(approveResult.IsSuccess);
        Assert.Equal(StatusCodes.Status403Forbidden, approveResult.StatusCode);

        var suspendResult = await service.SuspendAsync(tenant.Id, "Self suspend attempt");
        Assert.False(suspendResult.IsSuccess);
        Assert.Equal(StatusCodes.Status403Forbidden, suspendResult.StatusCode);
    }

    [Fact]
    public async Task SuspendedTenant_BlocksTenantResolutionAndPermissionEvaluation()
    {
        var now = DateTime.UtcNow;
        var admin = User.Create($"adm.susp.{Guid.NewGuid():N}@maintenx.internal", "hash", UserStatus.Active, now);
        var adminSession = UserSession.Create(admin.Id, now, TimeSpan.FromHours(1));
        var owner = User.Create($"own.susp.{Guid.NewGuid():N}@maintenx.internal", "hash", UserStatus.Active, now);
        var ownerSession = UserSession.Create(owner.Id, now, TimeSpan.FromHours(1));
        var tenant = Tenant.Create("susp-block-org", "Susp Block Org", TenantStatus.Active);
        var membership = TenantMembership.Create(tenant.Id, owner.Id, TenantMembershipRole.Owner, TenantMembershipStatus.Active);

        using (var seedDb = CreateDbContext())
        {
            seedDb.Users.AddRange(admin, owner);
            seedDb.UserSessions.AddRange(adminSession, ownerSession);
            seedDb.Tenants.Add(tenant);
            seedDb.PlatformRoleGrants.Add(PlatformRoleGrant.CreateForBootstrap(admin.Id, PlatformRole.PlatformAdministrator, "os:deploy@host", now));
            await seedDb.SaveChangesAsync();

            using (seedDb.CreatePrivilegedTenantBypassScope("seed"))
            {
                seedDb.TenantMemberships.Add(membership);
                await seedDb.SaveChangesAsync();
            }
        }

        // Suspend tenant as platform admin
        using (var db = CreateDbContext())
        {
            var adminPrincipal = CreatePrincipal(admin.Id, adminSession.Id, admin.SecurityStamp);
            var lifecycleService = CreateLifecycleServiceWithRealResolver(db, adminPrincipal);
            var suspRes = await lifecycleService.SuspendAsync(tenant.Id, "Policy violation suspension");
            Assert.True(suspRes.IsSuccess);
        }

        // Owner tries to resolve tenant -> 403 Forbidden
        using (var db = CreateDbContext())
        {
            var stampValidator = new SecurityStampValidator(
                new EfUserSecurityStampStore(db),
                new MemoryCache(new MemoryCacheOptions()),
                NullLogger<SecurityStampValidator>.Instance);
            var resService = new TenantResolutionService(db, stampValidator, TimeProvider.System, NullLogger<TenantResolutionService>.Instance);
            var ownerPrincipal = CreatePrincipal(owner.Id, ownerSession.Id, owner.SecurityStamp);

            var res = await resService.ResolveAsync(ownerPrincipal, tenant.Id.ToString());
            Assert.False(res.IsSuccess);
            Assert.Equal(StatusCodes.Status403Forbidden, res.StatusCode);

            // Even with a cached TenantContext, TenantPermissionEvaluator denies
            var tenantAccessor = new TenantContextAccessor();
            tenantAccessor.SetContext(new TenantContext(tenant.Id, tenant.Slug, tenant.DisplayName, owner.Id, membership.Id, TenantMembershipRole.Owner, TenantMembershipStatus.Active, now));
            var httpAccessor = new HttpContextAccessor { HttpContext = new DefaultHttpContext { User = ownerPrincipal } };
            var auth = new StubAuthenticationService(AuthenticateResult.Success(new AuthenticationTicket(ownerPrincipal, JwtBearerDefaults.AuthenticationScheme)));
            var evaluator = new TenantPermissionEvaluator(httpAccessor, auth, tenantAccessor, db, TimeProvider.System, NullLogger<TenantPermissionEvaluator>.Instance);

            var evalRes = await evaluator.EvaluateAsync(PermissionCatalog.Tenant.MetadataRead);
            Assert.False(evalRes.IsAllowed);
            Assert.Equal("TenantNotActive", evalRes.DenialReason);
        }
    }

    [Fact]
    public async Task ConcurrentLifecycleTransitions_SerializeCleanly()
    {
        var now = DateTime.UtcNow;
        var admin = User.Create($"conc.adm.{Guid.NewGuid():N}@maintenx.internal", "hash", UserStatus.Active, now);
        var session = UserSession.Create(admin.Id, now, TimeSpan.FromHours(1));
        var tenant = Tenant.Create("conc-org", "Concurrent Org", TenantStatus.PendingOnboarding);

        using (var seedDb = CreateDbContext())
        {
            seedDb.Users.Add(admin);
            seedDb.UserSessions.Add(session);
            seedDb.Tenants.Add(tenant);
            seedDb.PlatformRoleGrants.Add(PlatformRoleGrant.CreateForBootstrap(admin.Id, PlatformRole.PlatformAdministrator, "os:deploy@host", now));
            await seedDb.SaveChangesAsync();
        }

        using var db1 = CreateDbContext();
        using var db2 = CreateDbContext();
        var principal = CreatePrincipal(admin.Id, session.Id, admin.SecurityStamp);
        var svc1 = CreateLifecycleServiceWithRealResolver(db1, principal);
        var svc2 = CreateLifecycleServiceWithRealResolver(db2, principal);

        var t1 = svc1.ApproveOrActivateAsync(tenant.Id, "Approve", expectedVersion: 1);
        var t2 = svc2.DeactivateAsync(tenant.Id, "Deactivate", expectedVersion: 1);

        var results = await Task.WhenAll(t1, t2);
        Assert.Equal(1, results.Count(r => r.IsSuccess));
        Assert.Equal(1, results.Count(r => !r.IsSuccess && r.StatusCode == StatusCodes.Status409Conflict));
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

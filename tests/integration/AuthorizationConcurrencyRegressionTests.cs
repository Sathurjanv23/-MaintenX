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
/// FEAT-004 Task 4.9.3 — Final Authorization Concurrency Regression Suite.
/// Validates PostgreSQL advisory-lock serialization on:
/// 1. Concurrent invitation acceptance race (exactly 1 succeeds, 1 returns 409 Conflict).
/// </summary>
public class AuthorizationConcurrencyRegressionTests : IAsyncLifetime
{
    private readonly IConfiguration _configuration;
    private readonly string _adminConnectionString;
    private readonly string _testConnectionString;
    private string _databaseName = string.Empty;
    private string _isolatedConnectionString = string.Empty;

    public AuthorizationConcurrencyRegressionTests()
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

    private sealed class StubEvaluator(Guid userId, Guid tenantId, Guid membershipId, TenantMembershipRole role) : ITenantPermissionEvaluator
    {
        public Task<PermissionEvaluationResult> EvaluateAsync(PermissionKey? permission, Guid? expectedTenantId = null, CancellationToken cancellationToken = default) =>
            Task.FromResult(PermissionEvaluationResult.AllowTenant(userId, tenantId, membershipId, role, permission ?? PermissionCatalog.Tenant.MembersInvite));
    }

    [Fact]
    public async Task ConcurrentInvitationAcceptance_SerializesCleanly_SingleMembershipCreated()
    {
        var now = DateTime.UtcNow;
        var owner = User.Create($"cc.own.{Guid.NewGuid():N}@maintenx.internal", "hash", UserStatus.Active, now);
        var inviteeEmail = $"cc.inv.{Guid.NewGuid():N}@maintenx.internal";
        var invitee = User.Create(inviteeEmail, "hash", UserStatus.Active, now);
        var inviteeEmailVerification = EmailVerificationToken.Create(invitee.Id, inviteeEmail, System.Security.Cryptography.SHA256.HashData(Guid.NewGuid().ToByteArray()), now);
        inviteeEmailVerification.MarkVerified(now);
        var inviteeSession = UserSession.Create(invitee.Id, now, TimeSpan.FromHours(1));
        var tenant = Tenant.Create("cc-org", "Concurrent Org", TenantStatus.Active);
        var ownerMem = TenantMembership.Create(tenant.Id, owner.Id, TenantMembershipRole.Owner, TenantMembershipStatus.Active);

        using (var seedDb = CreateDbContext())
        {
            seedDb.Users.AddRange(owner, invitee);
            seedDb.EmailVerificationTokens.Add(inviteeEmailVerification);
            seedDb.UserSessions.Add(inviteeSession);
            seedDb.Tenants.Add(tenant);
            using (seedDb.CreatePrivilegedTenantBypassScope("seed"))
            {
                seedDb.TenantMemberships.Add(ownerMem);
                await seedDb.SaveChangesAsync();
            }
        }

        string rawToken;
        var ownerAcc = new TenantContextAccessor();
        ownerAcc.SetContext(new TenantContext(tenant.Id, tenant.Slug, tenant.DisplayName, owner.Id, ownerMem.Id, TenantMembershipRole.Owner, TenantMembershipStatus.Active, now));
        using (var createDb = CreateDbContext(ownerAcc))
        {
            var createSvc = new TenantInvitationService(
                createDb,
                new StubEvaluator(owner.Id, tenant.Id, ownerMem.Id, TenantMembershipRole.Owner),
                new HttpContextAccessor(),
                new StubAuth(new ClaimsPrincipal()),
                TimeProvider.System,
                NullLogger<TenantInvitationService>.Instance);
            rawToken = (await createSvc.CreateInvitationAsync(new CreateTenantInvitationRequest(inviteeEmail, TenantMembershipRole.Member))).RawToken!;
        }

        var principal = CreatePrincipal(invitee.Id, inviteeSession.Id, invitee.SecurityStamp);
        using var db1 = CreateDbContext();
        using var db2 = CreateDbContext();

        var svc1 = new TenantInvitationService(db1, new StubEvaluator(Guid.Empty, Guid.Empty, Guid.Empty, TenantMembershipRole.Member), new HttpContextAccessor { HttpContext = new DefaultHttpContext { User = principal } }, new StubAuth(principal), TimeProvider.System, NullLogger<TenantInvitationService>.Instance);
        var svc2 = new TenantInvitationService(db2, new StubEvaluator(Guid.Empty, Guid.Empty, Guid.Empty, TenantMembershipRole.Member), new HttpContextAccessor { HttpContext = new DefaultHttpContext { User = principal } }, new StubAuth(principal), TimeProvider.System, NullLogger<TenantInvitationService>.Instance);

        var results = await Task.WhenAll(
            svc1.AcceptInvitationAsync(new AcceptTenantInvitationRequest(rawToken)),
            svc2.AcceptInvitationAsync(new AcceptTenantInvitationRequest(rawToken)));

        Assert.Equal(1, results.Count(r => r.IsSuccess));
        Assert.Equal(1, results.Count(r => !r.IsSuccess && r.StatusCode == 409));

        using var verifyDb = CreateDbContext();
        Assert.Equal(1, await verifyDb.TenantMemberships.IgnoreQueryFilters().CountAsync(m => m.TenantId == tenant.Id && m.UserId == invitee.Id));
    }
}

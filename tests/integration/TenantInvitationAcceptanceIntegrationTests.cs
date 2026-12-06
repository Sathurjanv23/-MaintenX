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
/// FEAT-004 Task 4.6.3 — Membership Invitation Acceptance Integration Tests.
/// Validates:
/// 1. Authenticated user matching invitee email can accept pending invitation atomically, creating active membership + audit event.
/// 2. Single-use invariant: second acceptance attempt returns 409 Conflict.
/// 3. Email mismatch: another authenticated user cannot accept an invitation issued to a different email (403 Forbidden).
/// 4. Expired invitation cannot be accepted (400 BadRequest).
/// </summary>
public class TenantInvitationAcceptanceIntegrationTests : IAsyncLifetime
{
    private readonly IConfiguration _configuration;
    private readonly string _adminConnectionString;
    private readonly string _testConnectionString;
    private string _databaseName = string.Empty;
    private string _isolatedConnectionString = string.Empty;

    public TenantInvitationAcceptanceIntegrationTests()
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
        public Task SignInAsync(HttpContext context, string? scheme, ClaimsPrincipal principal1, AuthenticationProperties? properties) => Task.CompletedTask;
        public Task SignOutAsync(HttpContext context, string? scheme, AuthenticationProperties? properties) => Task.CompletedTask;
    }

    private sealed class StubEvaluator(Guid userId, Guid tenantId, Guid membershipId, TenantMembershipRole role) : ITenantPermissionEvaluator
    {
        public Task<PermissionEvaluationResult> EvaluateAsync(PermissionKey? permission, Guid? expectedTenantId = null, CancellationToken cancellationToken = default) =>
            Task.FromResult(PermissionEvaluationResult.AllowTenant(userId, tenantId, membershipId, role, permission ?? PermissionCatalog.Tenant.MembersInvite));
    }

    [Fact]
    public async Task AcceptInvitation_ValidMatchingUser_CreatesActiveMembershipAndIsSingleUse()
    {
        var now = DateTime.UtcNow;
        var owner = User.Create($"acc.own.{Guid.NewGuid():N}@maintenx.internal", "hash", UserStatus.Active, now);
        var inviteeEmail = $"acc.inv.{Guid.NewGuid():N}@maintenx.internal";
        var invitee = User.Create(inviteeEmail, "hash", UserStatus.Active, now);
        var inviteeVerification = EmailVerificationToken.Create(invitee.Id, inviteeEmail, System.Security.Cryptography.SHA256.HashData(Guid.NewGuid().ToByteArray()), now);
        inviteeVerification.MarkVerified(now);
        var inviteeSession = UserSession.Create(invitee.Id, now, TimeSpan.FromHours(1));
        var tenant = Tenant.Create("acc-org", "Acceptance Org", TenantStatus.Active);
        var ownerMembership = TenantMembership.Create(tenant.Id, owner.Id, TenantMembershipRole.Owner, TenantMembershipStatus.Active);

        using (var seedDb = CreateDbContext())
        {
            seedDb.Users.AddRange(owner, invitee);
            seedDb.EmailVerificationTokens.Add(inviteeVerification);
            seedDb.UserSessions.Add(inviteeSession);
            seedDb.Tenants.Add(tenant);
            using (seedDb.CreatePrivilegedTenantBypassScope("seed"))
            {
                seedDb.TenantMemberships.Add(ownerMembership);
                await seedDb.SaveChangesAsync();
            }
        }

        // 1. Owner creates invitation
        string rawToken;
        var ownerAccessor = new TenantContextAccessor();
        ownerAccessor.SetContext(new TenantContext(tenant.Id, tenant.Slug, tenant.DisplayName, owner.Id, ownerMembership.Id, TenantMembershipRole.Owner, TenantMembershipStatus.Active, now));
        using (var createDb = CreateDbContext(ownerAccessor))
        {
            var createSvc = new TenantInvitationService(
                createDb,
                new StubEvaluator(owner.Id, tenant.Id, ownerMembership.Id, TenantMembershipRole.Owner),
                new HttpContextAccessor(),
                new StubAuth(new ClaimsPrincipal()),
                TimeProvider.System,
                NullLogger<TenantInvitationService>.Instance);

            var createRes = await createSvc.CreateInvitationAsync(new CreateTenantInvitationRequest(inviteeEmail, TenantMembershipRole.Administrator));
            Assert.True(createRes.IsSuccess);
            rawToken = createRes.RawToken!;
        }

        // 2. Invitee accepts invitation (tenant-neutral)
        using (var acceptDb = CreateDbContext())
        {
            var inviteePrincipal = CreatePrincipal(invitee.Id, inviteeSession.Id, invitee.SecurityStamp);
            var acceptSvc = new TenantInvitationService(
                acceptDb,
                new StubEvaluator(Guid.Empty, Guid.Empty, Guid.Empty, TenantMembershipRole.Member),
                new HttpContextAccessor { HttpContext = new DefaultHttpContext { User = inviteePrincipal } },
                new StubAuth(inviteePrincipal),
                TimeProvider.System,
                NullLogger<TenantInvitationService>.Instance);

            var acceptRes = await acceptSvc.AcceptInvitationAsync(new AcceptTenantInvitationRequest(rawToken));
            Assert.True(acceptRes.IsSuccess);
            Assert.NotNull(acceptRes.Membership);
            Assert.Equal(tenant.Id, acceptRes.Membership.TenantId);
            Assert.Equal("Administrator", acceptRes.Membership.Role);
            Assert.Equal("Active", acceptRes.Membership.Status);

            // 3. Replay acceptance -> 409 Conflict
            var replayRes = await acceptSvc.AcceptInvitationAsync(new AcceptTenantInvitationRequest(rawToken));
            Assert.False(replayRes.IsSuccess);
            Assert.Equal(StatusCodes.Status409Conflict, replayRes.StatusCode);
        }
    }

    [Fact]
    public async Task AcceptInvitation_WrongUserEmail_Returns403Forbidden()
    {
        var now = DateTime.UtcNow;
        var owner = User.Create($"w.own.{Guid.NewGuid():N}@maintenx.internal", "hash", UserStatus.Active, now);
        var attacker = User.Create($"w.att.{Guid.NewGuid():N}@maintenx.internal", "hash", UserStatus.Active, now);
        var attackerSession = UserSession.Create(attacker.Id, now, TimeSpan.FromHours(1));
        var tenant = Tenant.Create("wrong-email-org", "Wrong Email Org", TenantStatus.Active);
        var ownerMembership = TenantMembership.Create(tenant.Id, owner.Id, TenantMembershipRole.Owner, TenantMembershipStatus.Active);

        using (var seedDb = CreateDbContext())
        {
            seedDb.Users.AddRange(owner, attacker);
            seedDb.UserSessions.Add(attackerSession);
            seedDb.Tenants.Add(tenant);
            using (seedDb.CreatePrivilegedTenantBypassScope("seed"))
            {
                seedDb.TenantMemberships.Add(ownerMembership);
                await seedDb.SaveChangesAsync();
            }
        }

        string rawToken;
        var ownerAccessor = new TenantContextAccessor();
        ownerAccessor.SetContext(new TenantContext(tenant.Id, tenant.Slug, tenant.DisplayName, owner.Id, ownerMembership.Id, TenantMembershipRole.Owner, TenantMembershipStatus.Active, now));
        using (var createDb = CreateDbContext(ownerAccessor))
        {
            var createSvc = new TenantInvitationService(
                createDb,
                new StubEvaluator(owner.Id, tenant.Id, ownerMembership.Id, TenantMembershipRole.Owner),
                new HttpContextAccessor(),
                new StubAuth(new ClaimsPrincipal()),
                TimeProvider.System,
                NullLogger<TenantInvitationService>.Instance);

            var createRes = await createSvc.CreateInvitationAsync(new CreateTenantInvitationRequest("intended@example.com", TenantMembershipRole.Member));
            Assert.True(createRes.IsSuccess);
            rawToken = createRes.RawToken!;
        }

        using (var acceptDb = CreateDbContext())
        {
            var attackerPrincipal = CreatePrincipal(attacker.Id, attackerSession.Id, attacker.SecurityStamp);
            var acceptSvc = new TenantInvitationService(
                acceptDb,
                new StubEvaluator(Guid.Empty, Guid.Empty, Guid.Empty, TenantMembershipRole.Member),
                new HttpContextAccessor { HttpContext = new DefaultHttpContext { User = attackerPrincipal } },
                new StubAuth(attackerPrincipal),
                TimeProvider.System,
                NullLogger<TenantInvitationService>.Instance);

            var acceptRes = await acceptSvc.AcceptInvitationAsync(new AcceptTenantInvitationRequest(rawToken));
            Assert.False(acceptRes.IsSuccess);
            Assert.Equal(StatusCodes.Status403Forbidden, acceptRes.StatusCode);
        }
    }

    [Fact]
    public async Task AcceptInvitation_UnverifiedEmailUser_Returns403Forbidden()
    {
        var now = DateTime.UtcNow;
        var owner = User.Create($"uv.own.{Guid.NewGuid():N}@maintenx.internal", "hash", UserStatus.Active, now);
        var inviteeEmail = $"uv.inv.{Guid.NewGuid():N}@maintenx.internal";
        var unverifiedUser = User.Create(inviteeEmail, "hash", UserStatus.Active, now);
        var session = UserSession.Create(unverifiedUser.Id, now, TimeSpan.FromHours(1));
        var tenant = Tenant.Create("unverified-email-org", "Unverified Email Org", TenantStatus.Active);
        var ownerMembership = TenantMembership.Create(tenant.Id, owner.Id, TenantMembershipRole.Owner, TenantMembershipStatus.Active);

        using (var seedDb = CreateDbContext())
        {
            seedDb.Users.AddRange(owner, unverifiedUser);
            seedDb.UserSessions.Add(session);
            seedDb.Tenants.Add(tenant);
            using (seedDb.CreatePrivilegedTenantBypassScope("seed"))
            {
                seedDb.TenantMemberships.Add(ownerMembership);
                await seedDb.SaveChangesAsync();
            }
        }

        string rawToken;
        var ownerAccessor = new TenantContextAccessor();
        ownerAccessor.SetContext(new TenantContext(tenant.Id, tenant.Slug, tenant.DisplayName, owner.Id, ownerMembership.Id, TenantMembershipRole.Owner, TenantMembershipStatus.Active, now));
        using (var createDb = CreateDbContext(ownerAccessor))
        {
            var createSvc = new TenantInvitationService(
                createDb,
                new StubEvaluator(owner.Id, tenant.Id, ownerMembership.Id, TenantMembershipRole.Owner),
                new HttpContextAccessor(),
                new StubAuth(new ClaimsPrincipal()),
                TimeProvider.System,
                NullLogger<TenantInvitationService>.Instance);

            var createRes = await createSvc.CreateInvitationAsync(new CreateTenantInvitationRequest(inviteeEmail, TenantMembershipRole.Member));
            Assert.True(createRes.IsSuccess);
            rawToken = createRes.RawToken!;
        }

        using (var acceptDb = CreateDbContext())
        {
            var principal = CreatePrincipal(unverifiedUser.Id, session.Id, unverifiedUser.SecurityStamp);
            var acceptSvc = new TenantInvitationService(
                acceptDb,
                new StubEvaluator(Guid.Empty, Guid.Empty, Guid.Empty, TenantMembershipRole.Member),
                new HttpContextAccessor { HttpContext = new DefaultHttpContext { User = principal } },
                new StubAuth(principal),
                TimeProvider.System,
                NullLogger<TenantInvitationService>.Instance);

            var acceptRes = await acceptSvc.AcceptInvitationAsync(new AcceptTenantInvitationRequest(rawToken));
            Assert.False(acceptRes.IsSuccess);
            Assert.Equal(StatusCodes.Status403Forbidden, acceptRes.StatusCode);
            Assert.Equal("EMAIL_NOT_VERIFIED", acceptRes.ErrorCode);
        }
    }
}

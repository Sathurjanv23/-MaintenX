namespace MaintenX.IntegrationTests;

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
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using System.Security.Claims;
using Xunit;

/// <summary>
/// FEAT-004 Task 4.6.2 — Membership Invitation Creation Integration Tests.
/// Validates:
/// 1. Owner can invite Administrator or Member; raw token is returned once and only SHA-256 hash is persisted.
/// 2. Administrator can invite Member, but is denied inviting Administrator or Owner.
/// 3. Duplicate pending invitation for the same email in the same tenant returns 409 Conflict.
/// 4. Durable TenantAuditEvent is persisted atomically.
/// </summary>
public class TenantInvitationCreationIntegrationTests : IAsyncLifetime
{
    private readonly IConfiguration _configuration;
    private readonly string _adminConnectionString;
    private readonly string _testConnectionString;
    private string _databaseName = string.Empty;
    private string _isolatedConnectionString = string.Empty;

    public TenantInvitationCreationIntegrationTests()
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

    private MaintenXDbContext CreateDbContext(ITenantContextAccessor? tenantContextAccessor = null)
    {
        var options = new DbContextOptionsBuilder<MaintenXDbContext>()
            .UseNpgsql(_isolatedConnectionString)
            .Options;

        return new MaintenXDbContext(options, tenantContextAccessor);
    }

    private sealed class StubEvaluator(Guid userId, Guid tenantId, Guid membershipId, TenantMembershipRole role) : ITenantPermissionEvaluator
    {
        public Task<PermissionEvaluationResult> EvaluateAsync(PermissionKey? permission, Guid? expectedTenantId = null, CancellationToken cancellationToken = default) =>
            Task.FromResult(PermissionEvaluationResult.AllowTenant(userId, tenantId, membershipId, role, permission ?? PermissionCatalog.Tenant.MembersInvite));
    }

    private sealed class StubAuthService : IAuthenticationService
    {
        public Task<AuthenticateResult> AuthenticateAsync(HttpContext context, string? scheme) => Task.FromResult(AuthenticateResult.NoResult());
        public Task ChallengeAsync(HttpContext context, string? scheme, AuthenticationProperties? properties) => Task.CompletedTask;
        public Task ForbidAsync(HttpContext context, string? scheme, AuthenticationProperties? properties) => Task.CompletedTask;
        public Task SignInAsync(HttpContext context, string? scheme, ClaimsPrincipal principal, AuthenticationProperties? properties) => Task.CompletedTask;
        public Task SignOutAsync(HttpContext context, string? scheme, AuthenticationProperties? properties) => Task.CompletedTask;
    }

    [Fact]
    public async Task Owner_CreatesInvitation_StoresOnlyTokenHashAndEmitsAudit()
    {
        var now = DateTime.UtcNow;
        var owner = User.Create($"inv.own.{Guid.NewGuid():N}@maintenx.internal", "hash", UserStatus.Active, now);
        var tenant = Tenant.Create("inv-org", "Invitation Org", TenantStatus.Active);
        var membership = TenantMembership.Create(tenant.Id, owner.Id, TenantMembershipRole.Owner, TenantMembershipStatus.Active);

        using (var seedDb = CreateDbContext())
        {
            seedDb.Users.Add(owner);
            seedDb.Tenants.Add(tenant);
            using (seedDb.CreatePrivilegedTenantBypassScope("seed"))
            {
                seedDb.TenantMemberships.Add(membership);
                await seedDb.SaveChangesAsync();
            }
        }

        var tenantAccessor = new TenantContextAccessor();
        tenantAccessor.SetContext(new TenantContext(tenant.Id, tenant.Slug, tenant.DisplayName, owner.Id, membership.Id, TenantMembershipRole.Owner, TenantMembershipStatus.Active, now));

        using var db = CreateDbContext(tenantAccessor);
        var service = new TenantInvitationService(
            db,
            new StubEvaluator(owner.Id, tenant.Id, membership.Id, TenantMembershipRole.Owner),
            new HttpContextAccessor(),
            new StubAuthService(),
            TimeProvider.System,
            NullLogger<TenantInvitationService>.Instance);

        var res = await service.CreateInvitationAsync(new CreateTenantInvitationRequest("NewAdmin@Example.COM", TenantMembershipRole.Administrator));

        Assert.True(res.IsSuccess);
        Assert.Equal(StatusCodes.Status201Created, res.StatusCode);
        Assert.NotNull(res.RawToken);
        Assert.NotNull(res.Invitation);
        Assert.Equal("newadmin@example.com", res.Invitation.InviteeEmail);

        // Verify DB stores SHA-256 hash, never raw token
        using var verifyDb = CreateDbContext();
        var persisted = await verifyDb.TenantInvitations.IgnoreQueryFilters().SingleAsync(i => i.Id == res.Invitation.Id);
        Assert.NotEqual(res.RawToken, persisted.TokenHash);
        Assert.Equal(TenantInvitationService.ComputeTokenHash(res.RawToken), persisted.TokenHash);

        var audit = await verifyDb.TenantAuditEvents.SingleAsync(a => a.TenantId == tenant.Id && a.Action == "TenantInvitationCreated");
        Assert.Equal(owner.Id, audit.ActorUserId);

        // Duplicate pending invitation -> 409 Conflict
        var dupRes = await service.CreateInvitationAsync(new CreateTenantInvitationRequest("newadmin@example.com", TenantMembershipRole.Member));
        Assert.False(dupRes.IsSuccess);
        Assert.Equal(StatusCodes.Status409Conflict, dupRes.StatusCode);
    }

    [Fact]
    public async Task Administrator_CanInviteMember_DeniedInvitingAdministratorOrOwner()
    {
        var now = DateTime.UtcNow;
        var admin = User.Create($"inv.adm.{Guid.NewGuid():N}@maintenx.internal", "hash", UserStatus.Active, now);
        var tenant = Tenant.Create("inv-adm-org", "Invitation Adm Org", TenantStatus.Active);
        var membership = TenantMembership.Create(tenant.Id, admin.Id, TenantMembershipRole.Administrator, TenantMembershipStatus.Active);

        using (var seedDb = CreateDbContext())
        {
            seedDb.Users.Add(admin);
            seedDb.Tenants.Add(tenant);
            using (seedDb.CreatePrivilegedTenantBypassScope("seed"))
            {
                seedDb.TenantMemberships.Add(membership);
                await seedDb.SaveChangesAsync();
            }
        }

        var tenantAccessor = new TenantContextAccessor();
        tenantAccessor.SetContext(new TenantContext(tenant.Id, tenant.Slug, tenant.DisplayName, admin.Id, membership.Id, TenantMembershipRole.Administrator, TenantMembershipStatus.Active, now));

        using var db = CreateDbContext(tenantAccessor);
        var service = new TenantInvitationService(
            db,
            new StubEvaluator(admin.Id, tenant.Id, membership.Id, TenantMembershipRole.Administrator),
            new HttpContextAccessor(),
            new StubAuthService(),
            TimeProvider.System,
            NullLogger<TenantInvitationService>.Instance);

        var admInvite = await service.CreateInvitationAsync(new CreateTenantInvitationRequest("other@example.com", TenantMembershipRole.Administrator));
        Assert.False(admInvite.IsSuccess);
        Assert.Equal(StatusCodes.Status403Forbidden, admInvite.StatusCode);

        var ownInvite = await service.CreateInvitationAsync(new CreateTenantInvitationRequest("other@example.com", TenantMembershipRole.Owner));
        Assert.False(ownInvite.IsSuccess);
        Assert.Equal(StatusCodes.Status403Forbidden, ownInvite.StatusCode);

        var memInvite = await service.CreateInvitationAsync(new CreateTenantInvitationRequest("member@example.com", TenantMembershipRole.Member));
        Assert.True(memInvite.IsSuccess);
    }
}

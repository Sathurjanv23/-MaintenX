namespace MaintenX.IntegrationTests;

using MaintenX.Api.Application.Authorization.Contracts;
using MaintenX.Api.Application.Authorization.Services;
using MaintenX.Api.Domain.Auth;
using MaintenX.Api.Domain.Authorization;
using MaintenX.Api.Domain.Tenants;
using MaintenX.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

/// <summary>
/// FEAT-004 Task 4.7.3 — Authorization Audit Query Integration Tests.
/// Validates tenant-isolated audit queries (tenant.audit.read) and platform grant audit queries.
/// </summary>
public class AuthorizationAuditQueryIntegrationTests : IAsyncLifetime
{
    private readonly IConfiguration _configuration;
    private readonly string _adminConnectionString;
    private readonly string _testConnectionString;
    private string _databaseName = string.Empty;
    private string _isolatedConnectionString = string.Empty;

    public AuthorizationAuditQueryIntegrationTests()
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

    private sealed class StubTenantEval(Guid userId, Guid tenantId, TenantMembershipRole role) : ITenantPermissionEvaluator
    {
        public Task<PermissionEvaluationResult> EvaluateAsync(PermissionKey? permission, Guid? expectedTenantId = null, CancellationToken cancellationToken = default) =>
            Task.FromResult(TenantRolePermissionMap.HasPermission(role, permission)
                ? PermissionEvaluationResult.AllowTenant(userId, tenantId, Guid.NewGuid(), role, permission!)
                : PermissionEvaluationResult.DenyTenant("InsufficientTenantRolePermissions", permission, tenantId));
    }

    private sealed class StubPlatformResolver(bool allowed) : IPlatformGrantResolver
    {
        public Task<PlatformGrantResolutionResult> ResolveAsync(PermissionKey? permission, CancellationToken cancellationToken = default) =>
            Task.FromResult(allowed
                ? PlatformGrantResolutionResult.Allow(Guid.NewGuid(), Guid.NewGuid(), PlatformRole.PlatformAdministrator, permission ?? PermissionCatalog.Platform.TenantsRead)
                : PlatformGrantResolutionResult.Deny("NoActivePlatformGrant", permission));
    }

    [Fact]
    public async Task GetTenantAuditEventsAsync_IsolatesByTenant_AndDeniesMemberRole()
    {
        var now = DateTime.UtcNow;
        var tenantA = Guid.NewGuid();
        var tenantB = Guid.NewGuid();
        var grantId = Guid.NewGuid();

        using (var seedDb = CreateDbContext())
        {
            seedDb.TenantAuditEvents.Add(TenantAuditEvent.Create(tenantA, Guid.NewGuid(), "TenantCreated", "None", "Active", "Tenant A event", now));
            seedDb.TenantAuditEvents.Add(TenantAuditEvent.Create(tenantB, Guid.NewGuid(), "TenantCreated", "None", "Active", "Tenant B event", now));
            seedDb.SecurityAuditEvents.Add(SecurityAuditEvent.Create(
                SecurityAuditEventType.PlatformAdministratorRevoked,
                now,
                userId: Guid.NewGuid(),
                sessionId: null,
                clientIp: null,
                reason: SecurityAuditMetadata.Reasons.PlatformAdministratorRevocation,
                detectedLineage: $"grant_{grantId:N}",
                actionTaken: SecurityAuditMetadata.Actions.PlatformAdministratorRevoked));
            await seedDb.SaveChangesAsync();
        }

        using var db = CreateDbContext();

        // Owner in Tenant A sees ONLY Tenant A events
        var ownerSvc = new AuthorizationAuditQueryService(db, new StubTenantEval(Guid.NewGuid(), tenantA, TenantMembershipRole.Owner), new StubPlatformResolver(true), NullLogger<AuthorizationAuditQueryService>.Instance);
        var tenantRes = await ownerSvc.GetTenantAuditEventsAsync();
        Assert.True(tenantRes.IsSuccess);
        var ev = Assert.Single(tenantRes.Items);
        Assert.Equal("Tenant A event", ev.Reason);

        // Platform admin sees platform grant audit events
        var platRes = await ownerSvc.GetPlatformGrantAuditEventsAsync();
        Assert.True(platRes.IsSuccess);
        var platEv = Assert.Single(platRes.Items);
        Assert.Equal("PlatformAdministratorRevoked", platEv.EventType);

        // Member role denied tenant audit
        var memberSvc = new AuthorizationAuditQueryService(db, new StubTenantEval(Guid.NewGuid(), tenantA, TenantMembershipRole.Member), new StubPlatformResolver(false), NullLogger<AuthorizationAuditQueryService>.Instance);
        var deniedTenant = await memberSvc.GetTenantAuditEventsAsync();
        Assert.False(deniedTenant.IsSuccess);
        Assert.Equal(403, deniedTenant.StatusCode);

        // Standard user denied platform audit
        var deniedPlat = await memberSvc.GetPlatformGrantAuditEventsAsync();
        Assert.False(deniedPlat.IsSuccess);
        Assert.Equal(403, deniedPlat.StatusCode);
    }
}

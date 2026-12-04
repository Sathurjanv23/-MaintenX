namespace MaintenX.IntegrationTests;

using MaintenX.Api.Application.Authorization.Contracts;
using MaintenX.Api.Application.Authorization.Services;
using MaintenX.Api.Application.Tenancy.Services;
using MaintenX.Api.Domain.Authorization;
using MaintenX.Api.Domain.Tenants;
using MaintenX.Api.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

/// <summary>
/// FEAT-004 Task 4.5.2 — Platform Tenant Approval &amp; Lifecycle Service Integration Tests.
/// Validates onboarding approval, suspension, reactivation, terminal deactivation,
/// ExpectedVersion concurrency conflict handling, and durable TenantAuditEvent creation.
/// </summary>
public class PlatformTenantLifecycleIntegrationTests : IAsyncLifetime
{
    private readonly IConfiguration _configuration;
    private readonly string _adminConnectionString;
    private readonly string _testConnectionString;
    private string _databaseName = string.Empty;
    private string _isolatedConnectionString = string.Empty;

    public PlatformTenantLifecycleIntegrationTests()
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

    private sealed class StubGrantResolver(Guid actorUserId) : IPlatformGrantResolver
    {
        public Task<PlatformGrantResolutionResult> ResolveAsync(PermissionKey? permission, CancellationToken cancellationToken = default) =>
            Task.FromResult(PlatformGrantResolutionResult.Allow(
                actorUserId, Guid.NewGuid(), PlatformRole.PlatformAdministrator, permission ?? PermissionCatalog.Platform.TenantsActivate));
    }

    [Fact]
    public async Task FullLifecycle_ApproveSuspendReactivateDeactivate_RecordsAuditsAndEnforcesTerminalState()
    {
        var actorUserId = Guid.NewGuid();
        var tenant = Tenant.Create("lifecycle-corp", "Lifecycle Corp", TenantStatus.PendingOnboarding);

        using (var seedDb = CreateDbContext())
        {
            seedDb.Tenants.Add(tenant);
            await seedDb.SaveChangesAsync();
        }

        using var db = CreateDbContext();
        var service = new PlatformTenantLifecycleService(db, new StubGrantResolver(actorUserId), TimeProvider.System, NullLogger<PlatformTenantLifecycleService>.Instance);

        // 1. Approve PendingOnboarding -> Active
        var approveResult = await service.ApproveOrActivateAsync(tenant.Id, "Approved after KYC check", expectedVersion: 1);
        Assert.True(approveResult.IsSuccess);
        Assert.Equal("Active", approveResult.Response?.Status);

        // 2. Stale ExpectedVersion -> 409 Conflict
        var staleSuspend = await service.SuspendAsync(tenant.Id, "Stale check", expectedVersion: 1);
        Assert.False(staleSuspend.IsSuccess);
        Assert.Equal(StatusCodes.Status409Conflict, staleSuspend.StatusCode);

        // 3. Suspend Active -> Suspended
        var suspendResult = await service.SuspendAsync(tenant.Id, "Billing overdue", expectedVersion: 2);
        Assert.True(suspendResult.IsSuccess);
        Assert.Equal("Suspended", suspendResult.Response?.Status);

        // 4. Reactivate Suspended -> Active
        var reactivateResult = await service.ApproveOrActivateAsync(tenant.Id, "Payment received", expectedVersion: 3);
        Assert.True(reactivateResult.IsSuccess);
        Assert.Equal("Active", reactivateResult.Response?.Status);

        // 5. Deactivate Active -> Deactivated (Terminal)
        var deactivateResult = await service.DeactivateAsync(tenant.Id, "Account closed by request", expectedVersion: 4);
        Assert.True(deactivateResult.IsSuccess);
        Assert.Equal("Deactivated", deactivateResult.Response?.Status);

        // 6. Attempt activate Deactivated -> 400 InvalidState
        var invalidActivate = await service.ApproveOrActivateAsync(tenant.Id);
        Assert.False(invalidActivate.IsSuccess);
        Assert.Equal(StatusCodes.Status400BadRequest, invalidActivate.StatusCode);

        // 7. Verify 4 durable TenantAuditEvents
        using var verifyDb = CreateDbContext();
        var audits = await verifyDb.TenantAuditEvents
            .Where(a => a.TenantId == tenant.Id)
            .OrderBy(a => a.CreatedAtUtc)
            .ToListAsync();

        Assert.Equal(4, audits.Count);
        Assert.Equal("TenantOnboardingApproved", audits[0].Action);
        Assert.Equal("TenantSuspended", audits[1].Action);
        Assert.Equal("TenantActivated", audits[2].Action);
        Assert.Equal("TenantDeactivated", audits[3].Action);
        Assert.All(audits, a => Assert.Equal(actorUserId, a.ActorUserId));
    }
}

namespace MaintenX.IntegrationTests;

using MaintenX.Api.Application.Tenancy.Context;
using MaintenX.Api.Domain.Notifications;
using MaintenX.Api.Domain.Tenants;
using MaintenX.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Xunit;

public sealed class NotificationsPersistenceIntegrationTests : IAsyncLifetime
{
    private readonly IConfiguration _configuration;
    private readonly string _adminConnectionString;
    private readonly string _testConnectionString;
    private string _databaseName = string.Empty;
    private string _isolatedConnectionString = string.Empty;

    public NotificationsPersistenceIntegrationTests()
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
            async conn =>
            {
                var opts = new DbContextOptionsBuilder<MaintenXDbContext>().UseNpgsql(conn).Options;
                await using var db = new MaintenXDbContext(opts);
                await db.Database.MigrateAsync();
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

    private MaintenXDbContext CreateDbContext(ITenantContextAccessor? accessor = null) =>
        new(new DbContextOptionsBuilder<MaintenXDbContext>().UseNpgsql(_isolatedConnectionString).Options, accessor);

    [Fact]
    public async Task NotificationsTables_EnforceUniqueOccurrenceDeduplicationAndTenantIsolation()
    {
        var now = new DateTime(2026, 12, 10, 18, 0, 0, DateTimeKind.Utc);
        var tenantA = Tenant.Create("notif-a", "Notif A", TenantStatus.Active);
        var tenantB = Tenant.Create("notif-b", "Notif B", TenantStatus.Active);
        var userA = Guid.NewGuid();

        using (var seed = CreateDbContext())
        {
            seed.Tenants.AddRange(tenantA, tenantB);
            await seed.SaveChangesAsync();
        }

        var accA = new TenantContextAccessor();
        accA.SetContext(new TenantContext(tenantA.Id, tenantA.Slug, tenantA.DisplayName, userA, Guid.NewGuid(), TenantMembershipRole.Member, TenantMembershipStatus.Active, now));
        await using var dbA = CreateDbContext(accA);

        var outbox = NotificationOutboxEvent.Create(
            tenantA.Id, "WorkOrderAssigned", 1, "occ-1", null, "WorkOrder", Guid.NewGuid(), "{}", null, now);
        dbA.NotificationOutboxEvents.Add(outbox);
        await dbA.SaveChangesAsync();

        // Duplicate occurrence key in same tenant rejected by unique index
        var dupOutbox = NotificationOutboxEvent.Create(
            tenantA.Id, "WorkOrderAssigned", 1, "occ-1", null, "WorkOrder", Guid.NewGuid(), "{}", null, now);
        dbA.NotificationOutboxEvents.Add(dupOutbox);
        await Assert.ThrowsAsync<DbUpdateException>(() => dbA.SaveChangesAsync());
        dbA.ChangeTracker.Clear();

        // Tenant notification & delivery attempt persist cleanly
        var notif = TenantNotification.Create(
            tenantA.Id, userA, null, outbox.Id, "WorkOrderAssigned", "Info", "Title", "Body", "WorkOrder", outbox.ResourceId, now);
        var attempt = NotificationDeliveryAttempt.Record(
            tenantA.Id, outbox.Id, userA, NotificationChannel.InApp, $"inapp:{outbox.Id}:{userA}",
            NotificationDeliveryStatus.Sent, null, null, null, now);
        dbA.TenantNotifications.Add(notif);
        dbA.NotificationDeliveryAttempts.Add(attempt);
        await dbA.SaveChangesAsync();

        // Tenant B cannot see Tenant A's notification
        var accB = new TenantContextAccessor();
        accB.SetContext(new TenantContext(tenantB.Id, tenantB.Slug, tenantB.DisplayName, userA, Guid.NewGuid(), TenantMembershipRole.Member, TenantMembershipStatus.Active, now));
        await using var dbB = CreateDbContext(accB);
        Assert.Empty(await dbB.TenantNotifications.ToListAsync());
    }
}

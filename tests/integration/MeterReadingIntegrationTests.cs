namespace MaintenX.IntegrationTests;

using MaintenX.Api.Application.Assets.Contracts;
using MaintenX.Api.Application.Assets.Services;
using MaintenX.Api.Application.Authorization.Contracts;
using MaintenX.Api.Application.Authorization.Services;
using MaintenX.Api.Application.Facilities.Contracts;
using MaintenX.Api.Application.Facilities.Services;
using MaintenX.Api.Application.MaintenanceSchedules.Contracts;
using MaintenX.Api.Application.MaintenanceSchedules.Services;
using MaintenX.Api.Application.Tenancy.Context;
using MaintenX.Api.Application.WorkOrders.Contracts;
using MaintenX.Api.Application.WorkOrders.Services;
using MaintenX.Api.Domain.Auth;
using MaintenX.Api.Domain.Authorization;
using MaintenX.Api.Domain.MaintenanceSchedules;
using MaintenX.Api.Domain.Tenants;
using MaintenX.Api.Domain.WorkOrders;
using MaintenX.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

public sealed class MeterReadingIntegrationTests : IAsyncLifetime
{
    private readonly IConfiguration _configuration;
    private readonly string _adminConnectionString;
    private readonly string _testConnectionString;
    private string _databaseName = string.Empty;
    private string _isolatedConnectionString = string.Empty;

    public MeterReadingIntegrationTests()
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

    private sealed class StubEvaluator(Guid tenantId, Guid userId, Guid membershipId, TenantMembershipRole role) : ITenantPermissionEvaluator
    {
        public Task<PermissionEvaluationResult> EvaluateAsync(
            PermissionKey? permission,
            Guid? expectedTenantId = null,
            CancellationToken cancellationToken = default)
        {
            var allowed = permission is not null && TenantRolePermissionMap.HasPermission(role, permission);
            return Task.FromResult(allowed
                ? PermissionEvaluationResult.AllowTenant(userId, tenantId, membershipId, role, permission!)
                : PermissionEvaluationResult.DenyTenant("Denied", permission, tenantId));
        }
    }

    [Fact]
    public async Task MeterReadings_MonotonicityIdempotencyResetAndMultiThreshold_WorkEndToEnd()
    {
        var now = DateTime.UtcNow;
        var tenant = Tenant.Create("meter-org", "Meter Org", TenantStatus.Active);
        var owner = User.Create("meter-owner@example.com", "hash", UserStatus.Active, now);
        var ownerM = TenantMembership.Create(tenant.Id, owner.Id, TenantMembershipRole.Owner, TenantMembershipStatus.Active);

        using (var seed = CreateDbContext())
        {
            seed.Tenants.Add(tenant);
            seed.Users.Add(owner);
            using (seed.CreatePrivilegedTenantBypassScope("Seed meter test"))
            {
                seed.TenantMemberships.Add(ownerM);
                await seed.SaveChangesAsync();
            }
        }

        var accessor = new TenantContextAccessor();
        accessor.SetContext(new TenantContext(tenant.Id, tenant.Slug, tenant.DisplayName, owner.Id, ownerM.Id, TenantMembershipRole.Owner, TenantMembershipStatus.Active, now));
        using var db = CreateDbContext(accessor);

        var eval = new StubEvaluator(tenant.Id, owner.Id, ownerM.Id, TenantMembershipRole.Owner);
        var siteAccess = new SiteAccessEvaluator(db, eval, TimeProvider.System);
        var facSvc = new FacilityService(db, eval, siteAccess, TimeProvider.System, NullLogger<FacilityService>.Instance);
        var astSvc = new AssetService(db, eval, siteAccess, TimeProvider.System, NullLogger<AssetService>.Instance);
        var meterSvc = new MeterReadingService(db, eval, siteAccess, TimeProvider.System, NullLogger<MeterReadingService>.Instance);

        var site = (await facSvc.CreateSiteAsync(new CreateSiteRequest("S1", "Plant 1"))).Data!;
        var cat = (await astSvc.CreateCategoryAsync(new CreateAssetCategoryRequest("GEN", "Generators"))).Data!;
        var asset = (await astSvc.CreateAssetAsync(new CreateAssetRequest(cat.Id, "GEN-01", "Backup Gen", site.Id))).Data!;

        var runtimeRule = RuntimeRecurrenceRule.Create(EquipmentMeterUnit.OperatingHours, 100m, 0m, maxOccurrencesPerBatch: 5);
        var sched = MaintenanceSchedule.CreateRuntime(
            tenant.Id, "PM-GEN-100", "100hr Oil Change", "Change oil & filter", null,
            WorkOrderCategory.Mechanical, WorkOrderPriority.High, 120,
            site.Id, null, null, null, asset.Id, null, null, null,
            runtimeRule, now, null, owner.Id, now, activateImmediately: true);

        db.MaintenanceSchedules.Add(sched);
        await db.SaveChangesAsync();

        // Multi-threshold jump: 260 hours crosses 100 and 200 -> 2 pending occurrences
        var r1 = await meterSvc.RecordMeterReadingAsync(asset.Id, new RecordMeterReadingRequest(
            EquipmentMeterUnit.OperatingHours, EquipmentMeterReadingKind.Cumulative, 260m, now, "idem-1"));
        Assert.True(r1.IsSuccess, r1.ErrorMessage);
        Assert.Equal(2, r1.Data!.TriggeredOccurrences.Count);
        Assert.Equal(100m, r1.Data.TriggeredOccurrences[0].ThresholdValue);
        Assert.Equal(200m, r1.Data.TriggeredOccurrences[1].ThresholdValue);

        // Idempotent replay returns same reading and 0 new triggers
        var r1Replay = await meterSvc.RecordMeterReadingAsync(asset.Id, new RecordMeterReadingRequest(
            EquipmentMeterUnit.OperatingHours, EquipmentMeterReadingKind.Cumulative, 260m, now, "idem-1"));
        Assert.True(r1Replay.IsSuccess);
        Assert.Equal(r1.Data.Reading.Id, r1Replay.Data!.Reading.Id);
        Assert.Empty(r1Replay.Data.TriggeredOccurrences);

        // Non-monotonic cumulative reading (< 260) is rejected
        var nonMono = await meterSvc.RecordMeterReadingAsync(asset.Id, new RecordMeterReadingRequest(
            EquipmentMeterUnit.OperatingHours, EquipmentMeterReadingKind.Cumulative, 250m, now.AddMinutes(1)));
        Assert.False(nonMono.IsSuccess);
        Assert.Equal("NON_MONOTONIC_READING", nonMono.ErrorCode);

        // Incremental +50 => 310 crosses 300 threshold
        var r2 = await meterSvc.RecordMeterReadingAsync(asset.Id, new RecordMeterReadingRequest(
            EquipmentMeterUnit.OperatingHours, EquipmentMeterReadingKind.Incremental, 50m, now.AddMinutes(2)));
        Assert.True(r2.IsSuccess);
        Assert.Equal(310m, r2.Data!.Reading.CumulativeTotal);
        Assert.Single(r2.Data.TriggeredOccurrences);
        Assert.Equal(300m, r2.Data.TriggeredOccurrences[0].ThresholdValue);

        // Explicit Reset increments epoch to 2 and resets NextRuntimeThreshold to 0 + 100 = 100
        var reset = await meterSvc.RecordMeterReadingAsync(asset.Id, new RecordMeterReadingRequest(
            EquipmentMeterUnit.OperatingHours, EquipmentMeterReadingKind.Reset, 0m, now.AddMinutes(3), Notes: "New hour meter"));
        Assert.True(reset.IsSuccess);
        Assert.Equal(2, reset.Data!.Reading.Epoch);
        Assert.Empty(reset.Data.TriggeredOccurrences);

        // Subsequent 120 reading in epoch 2 crosses 100 in epoch 2
        var r3 = await meterSvc.RecordMeterReadingAsync(asset.Id, new RecordMeterReadingRequest(
            EquipmentMeterUnit.OperatingHours, EquipmentMeterReadingKind.Cumulative, 120m, now.AddMinutes(4)));
        Assert.True(r3.IsSuccess);
        Assert.Single(r3.Data!.TriggeredOccurrences);
        Assert.StartsWith("RUN:E2:", r3.Data.TriggeredOccurrences[0].OccurrenceKey);
    }
}

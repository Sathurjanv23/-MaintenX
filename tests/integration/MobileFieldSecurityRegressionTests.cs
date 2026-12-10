namespace MaintenX.IntegrationTests;

using System.Security.Cryptography;
using System.Text.Json;
using MaintenX.Api.Application.Authorization.Contracts;
using MaintenX.Api.Application.Authorization.Services;
using MaintenX.Api.Application.Facilities.Contracts;
using MaintenX.Api.Application.Facilities.Services;
using MaintenX.Api.Application.Tenancy.Context;
using MaintenX.Api.Application.WorkOrders.Contracts;
using MaintenX.Api.Application.WorkOrders.Services;
using MaintenX.Api.Domain.Auth;
using MaintenX.Api.Domain.Authorization;
using MaintenX.Api.Domain.Tenants;
using MaintenX.Api.Domain.WorkOrders;
using MaintenX.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

public sealed class MobileFieldSecurityRegressionTests : IAsyncLifetime
{
    private readonly IConfiguration _configuration;
    private readonly string _adminConnectionString;
    private readonly string _testConnectionString;
    private string _databaseName = string.Empty;
    private string _isolatedConnectionString = string.Empty;
    private string _tempStorageRoot = string.Empty;

    public MobileFieldSecurityRegressionTests()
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
        _tempStorageRoot = Path.Combine(Path.GetTempPath(), $"maintenx-sec-reg-{Guid.NewGuid():N}");
    }

    public async Task DisposeAsync()
    {
        if (!string.IsNullOrWhiteSpace(_tempStorageRoot) && Directory.Exists(_tempStorageRoot))
        {
            Directory.Delete(_tempStorageRoot, recursive: true);
        }
        if (!string.IsNullOrWhiteSpace(_databaseName))
        {
            await TestDatabaseGuard.DropDatabaseSafelyAsync(_databaseName, _adminConnectionString);
        }
    }

    private MaintenXDbContext CreateDbContext(ITenantContextAccessor? accessor = null) =>
        new(new DbContextOptionsBuilder<MaintenXDbContext>().UseNpgsql(_isolatedConnectionString).Options, accessor);

    private IAttachmentObjectStorage CreateStorage() =>
        new LocalPrivateAttachmentObjectStorage(new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Storage:LocalPrivateRoot"] = _tempStorageRoot })
            .Build());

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

    private static JsonElement ToJsonElement(object obj) =>
        JsonDocument.Parse(JsonSerializer.Serialize(obj)).RootElement.Clone();

    [Fact]
    public async Task MobileExecution_EnforcesCrossSiteCrossAssigneeAndSyncSignOffReplaySecurity()
    {
        var now = new DateTime(2026, 12, 10, 16, 30, 0, DateTimeKind.Utc);
        var tenantA = Tenant.Create("sec-a", "Tenant A", TenantStatus.Active);
        var tenantB = Tenant.Create("sec-b", "Tenant B", TenantStatus.Active);
        var ownerA = User.Create("sec-owner-a@example.com", "hash", UserStatus.Active, now);
        var techA = User.Create("sec-tech-a@example.com", "hash", UserStatus.Active, now);
        var peerA = User.Create("sec-peer-a@example.com", "hash", UserStatus.Active, now);
        var ownerB = User.Create("sec-owner-b@example.com", "hash", UserStatus.Active, now);

        var ownerAM = TenantMembership.Create(tenantA.Id, ownerA.Id, TenantMembershipRole.Owner, TenantMembershipStatus.Active);
        var techAM = TenantMembership.Create(tenantA.Id, techA.Id, TenantMembershipRole.Member, TenantMembershipStatus.Active);
        var peerAM = TenantMembership.Create(tenantA.Id, peerA.Id, TenantMembershipRole.Member, TenantMembershipStatus.Active);
        var ownerBM = TenantMembership.Create(tenantB.Id, ownerB.Id, TenantMembershipRole.Owner, TenantMembershipStatus.Active);

        using (var seed = CreateDbContext())
        {
            seed.Tenants.AddRange(tenantA, tenantB);
            seed.Users.AddRange(ownerA, techA, peerA, ownerB);
            using (seed.CreatePrivilegedTenantBypassScope("Seed security regression"))
            {
                seed.TenantMemberships.AddRange(ownerAM, techAM, peerAM, ownerBM);
                await seed.SaveChangesAsync();
            }
        }

        var accOwnerA = new TenantContextAccessor();
        accOwnerA.SetContext(new TenantContext(tenantA.Id, tenantA.Slug, tenantA.DisplayName, ownerA.Id, ownerAM.Id, TenantMembershipRole.Owner, TenantMembershipStatus.Active, now));
        await using var dbOwnerA = CreateDbContext(accOwnerA);
        var evalOwnerA = new StubEvaluator(tenantA.Id, ownerA.Id, ownerAM.Id, TenantMembershipRole.Owner);
        var siteAccessOwnerA = new SiteAccessEvaluator(dbOwnerA, evalOwnerA, TimeProvider.System);
        var facOwnerA = new FacilityService(dbOwnerA, evalOwnerA, siteAccessOwnerA, TimeProvider.System, NullLogger<FacilityService>.Instance);
        var woOwnerA = new WorkOrderService(dbOwnerA, evalOwnerA, siteAccessOwnerA, TimeProvider.System, NullLogger<WorkOrderService>.Instance);

        var site1Id = (await facOwnerA.CreateSiteAsync(new CreateSiteRequest("SEC-S1", "Site 1", null, null, null, null, null))).Data!.Id;
        var site2Id = (await facOwnerA.CreateSiteAsync(new CreateSiteRequest("SEC-S2", "Site 2", null, null, null, null, null))).Data!.Id;
        await siteAccessOwnerA.GrantSiteAssignmentAsync(new GrantSiteAssignmentRequest(techAM.Id, site1Id));
        await siteAccessOwnerA.GrantSiteAssignmentAsync(new GrantSiteAssignmentRequest(peerAM.Id, site1Id));

        var woSite1 = (await woOwnerA.CreateWorkOrderAsync(new CreateWorkOrderRequest(
            "Site 1 WO", "Safety check", WorkOrderCategory.Safety, WorkOrderPriority.High, site1Id, null, null, null, null, "Wear PPE", null, null))).Data!;
        await woOwnerA.AssignWorkOrderAsync(woSite1.Id, new AssignWorkOrderRequest(techA.Id, woSite1.Version));

        var woSite2 = (await woOwnerA.CreateWorkOrderAsync(new CreateWorkOrderRequest(
            "Site 2 WO", "Restricted", WorkOrderCategory.Safety, WorkOrderPriority.Low, site2Id, null, null, null, null, null, null, null))).Data!;

        var storage = CreateStorage();

        // 1. Cross-site denial for techA on site2 work order
        var accTech = new TenantContextAccessor();
        accTech.SetContext(new TenantContext(tenantA.Id, tenantA.Slug, tenantA.DisplayName, techA.Id, techAM.Id, TenantMembershipRole.Member, TenantMembershipStatus.Active, now));
        await using var dbTech = CreateDbContext(accTech);
        var evalTech = new StubEvaluator(tenantA.Id, techA.Id, techAM.Id, TenantMembershipRole.Member);
        var siteAccessTech = new SiteAccessEvaluator(dbTech, evalTech, TimeProvider.System);
        var attTech = new WorkOrderAttachmentService(dbTech, evalTech, siteAccessTech, storage, TimeProvider.System);
        var signOffTech = new WorkOrderSignOffService(dbTech, evalTech, siteAccessTech, TimeProvider.System);
        var woTech = new WorkOrderService(dbTech, evalTech, siteAccessTech, TimeProvider.System, NullLogger<WorkOrderService>.Instance);
        var syncTech = new MobileSyncService(dbTech, evalTech, woTech, TimeProvider.System, signOffTech);

        var sha = Convert.ToHexString(SHA256.HashData("test-bytes"u8.ToArray()));
        var crossSiteAtt = await attTech.InitiateUploadAsync(woSite2.Id, new InitiateAttachmentUploadRequest(
            WorkOrderAttachmentKind.BeforePhoto, "x.png", "image/png", 10, sha));
        Assert.False(crossSiteAtt.IsSuccess);
        Assert.Equal("SITE_ACCESS_DENIED", crossSiteAtt.ErrorCode);

        // 2. Wrong assignee (peerA has site1 access, but is NOT assigned to woSite1)
        var accPeer = new TenantContextAccessor();
        accPeer.SetContext(new TenantContext(tenantA.Id, tenantA.Slug, tenantA.DisplayName, peerA.Id, peerAM.Id, TenantMembershipRole.Member, TenantMembershipStatus.Active, now));
        await using var dbPeer = CreateDbContext(accPeer);
        var evalPeer = new StubEvaluator(tenantA.Id, peerA.Id, peerAM.Id, TenantMembershipRole.Member);
        var signOffPeer = new WorkOrderSignOffService(dbPeer, evalPeer, new SiteAccessEvaluator(dbPeer, evalPeer, TimeProvider.System), TimeProvider.System);
        var wrongAssigneeSignOff = await signOffPeer.SubmitSignOffAsync(woSite1.Id, new SubmitWorkOrderSignOffRequest(
            "Peer", "Contact", "Ack", null, sha, now));
        Assert.False(wrongAssigneeSignOff.IsSuccess);
        Assert.Equal("NOT_ASSIGNED_TECHNICIAN", wrongAssigneeSignOff.ErrorCode);

        // 3. Cross-tenant denial (ownerB in tenantB cannot access tenantA work order)
        var accOwnerB = new TenantContextAccessor();
        accOwnerB.SetContext(new TenantContext(tenantB.Id, tenantB.Slug, tenantB.DisplayName, ownerB.Id, ownerBM.Id, TenantMembershipRole.Owner, TenantMembershipStatus.Active, now));
        await using var dbOwnerB = CreateDbContext(accOwnerB);
        var evalOwnerB = new StubEvaluator(tenantB.Id, ownerB.Id, ownerBM.Id, TenantMembershipRole.Owner);
        var attOwnerB = new WorkOrderAttachmentService(dbOwnerB, evalOwnerB, new SiteAccessEvaluator(dbOwnerB, evalOwnerB, TimeProvider.System), storage, TimeProvider.System);
        var crossTenantAtt = await attOwnerB.ListAsync(woSite1.Id);
        Assert.False(crossTenantAtt.IsSuccess);

        // 4. Sync replay chain: SubmitResolution rejected before SafetyAck, succeeds after AckSafety -> StartWork -> SubmitSignOff
        var woCurrent = (await woTech.GetWorkOrderAsync(woSite1.Id)).Data!;
        var prematureRes = await syncTech.ProcessBatchAsync(new MobileSyncBatchRequest(
        [
            new MobileSyncOperationRequest("idem-premature", woSite1.Id, MobileSyncOperationType.SubmitResolution, woCurrent.Version, ToJsonElement(new
            {
                expectedVersion = woCurrent.Version,
                resolutionSummary = "Done",
                laborMinutes = 10,
                laborCost = 0m,
                partsCost = 0m
            }))
        ]));
        Assert.True(prematureRes.IsSuccess);
        Assert.Equal("Rejected", prematureRes.Data!.Outcomes[0].Status);

        var chainRes = await syncTech.ProcessBatchAsync(new MobileSyncBatchRequest(
        [
            new MobileSyncOperationRequest("idem-ack", woSite1.Id, MobileSyncOperationType.AcknowledgeSafety, woCurrent.Version, ToJsonElement(new { isConfirmed = true })),
            new MobileSyncOperationRequest("idem-start", woSite1.Id, MobileSyncOperationType.StartWork, woCurrent.Version, ToJsonElement(new { })),
            new MobileSyncOperationRequest("idem-signoff", woSite1.Id, MobileSyncOperationType.SubmitSignOff, woCurrent.Version + 1, ToJsonElement(new
            {
                signatoryName = "Customer A",
                signatoryRole = "Manager",
                acknowledgementStatement = "Verified",
                signatureSha256 = sha,
                capturedAtUtc = now
            })),
            new MobileSyncOperationRequest("idem-res", woSite1.Id, MobileSyncOperationType.SubmitResolution, woCurrent.Version + 1, ToJsonElement(new
            {
                expectedVersion = woCurrent.Version + 1,
                resolutionSummary = "Completed safely",
                laborMinutes = 25,
                laborCost = 50m,
                partsCost = 10m
            }))
        ]));
        Assert.True(chainRes.IsSuccess);
        Assert.All(chainRes.Data!.Outcomes, o => Assert.Equal("Acknowledged", o.Status));
    }
}

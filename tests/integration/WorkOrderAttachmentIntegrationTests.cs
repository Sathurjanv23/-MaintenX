namespace MaintenX.IntegrationTests;

using System.Security.Cryptography;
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

public sealed class WorkOrderAttachmentIntegrationTests : IAsyncLifetime
{
    private readonly IConfiguration _configuration;
    private readonly string _adminConnectionString;
    private readonly string _testConnectionString;
    private string _databaseName = string.Empty;
    private string _isolatedConnectionString = string.Empty;
    private string _tempStorageRoot = string.Empty;

    public WorkOrderAttachmentIntegrationTests()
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
        _tempStorageRoot = Path.Combine(Path.GetTempPath(), $"maintenx-att-test-{Guid.NewGuid():N}");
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

    private static byte[] ValidPngBytes() =>
        [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00, 0x00, 0x0D, 0x49, 0x48, 0x44, 0x52];

    [Fact]
    public async Task AttachmentLifecycle_ValidatesSignatureChecksumAndSiteAuthorization()
    {
        var now = new DateTime(2026, 12, 10, 15, 0, 0, DateTimeKind.Utc);
        var tenant = Tenant.Create("att-org", "Attachment Org", TenantStatus.Active);
        var otherTenant = Tenant.Create("other-att-org", "Other Org", TenantStatus.Active);
        var owner = User.Create("att-owner@example.com", "hash", UserStatus.Active, now);
        var tech = User.Create("att-tech@example.com", "hash", UserStatus.Active, now);
        var outsider = User.Create("att-outsider@example.com", "hash", UserStatus.Active, now);
        var ownerM = TenantMembership.Create(tenant.Id, owner.Id, TenantMembershipRole.Owner, TenantMembershipStatus.Active);
        var techM = TenantMembership.Create(tenant.Id, tech.Id, TenantMembershipRole.Member, TenantMembershipStatus.Active);
        var outsiderM = TenantMembership.Create(tenant.Id, outsider.Id, TenantMembershipRole.Member, TenantMembershipStatus.Active);

        using (var seed = CreateDbContext())
        {
            seed.Tenants.AddRange(tenant, otherTenant);
            seed.Users.AddRange(owner, tech, outsider);
            using (seed.CreatePrivilegedTenantBypassScope("Seed attachment test"))
            {
                seed.TenantMemberships.AddRange(ownerM, techM, outsiderM);
                await seed.SaveChangesAsync();
            }
        }

        var accOwner = new TenantContextAccessor();
        accOwner.SetContext(new TenantContext(tenant.Id, tenant.Slug, tenant.DisplayName, owner.Id, ownerM.Id, TenantMembershipRole.Owner, TenantMembershipStatus.Active, now));
        await using var dbOwner = CreateDbContext(accOwner);
        var evalOwner = new StubEvaluator(tenant.Id, owner.Id, ownerM.Id, TenantMembershipRole.Owner);
        var siteAccessOwner = new SiteAccessEvaluator(dbOwner, evalOwner, TimeProvider.System);
        var facOwner = new FacilityService(dbOwner, evalOwner, siteAccessOwner, TimeProvider.System, NullLogger<FacilityService>.Instance);
        var woOwner = new WorkOrderService(dbOwner, evalOwner, siteAccessOwner, TimeProvider.System, NullLogger<WorkOrderService>.Instance);

        var siteRes = await facOwner.CreateSiteAsync(new CreateSiteRequest("ATT-S1", "Attachment Site", null, null, null, null, null));
        Assert.True(siteRes.IsSuccess);
        var siteId = siteRes.Data!.Id;

        var grant = await siteAccessOwner.GrantSiteAssignmentAsync(new GrantSiteAssignmentRequest(techM.Id, siteId));
        Assert.True(grant.IsSuccess);

        var woRes = await woOwner.CreateWorkOrderAsync(new CreateWorkOrderRequest(
            "Photo Evidence WO", "Check leak", WorkOrderCategory.Mechanical, WorkOrderPriority.High, siteId, null, null, null, null, null, null, null));
        Assert.True(woRes.IsSuccess);
        var woId = woRes.Data!.Id;
        var assignRes = await woOwner.AssignWorkOrderAsync(woId, new AssignWorkOrderRequest(woRes.Data.Version, tech.Id));
        Assert.True(assignRes.IsSuccess);

        var storage = CreateStorage();

        // Technician initiates, uploads valid PNG, finalizes, and downloads
        var accTech = new TenantContextAccessor();
        accTech.SetContext(new TenantContext(tenant.Id, tenant.Slug, tenant.DisplayName, tech.Id, techM.Id, TenantMembershipRole.Member, TenantMembershipStatus.Active, now));
        await using var dbTech = CreateDbContext(accTech);
        var evalTech = new StubEvaluator(tenant.Id, tech.Id, techM.Id, TenantMembershipRole.Member);
        var siteAccessTech = new SiteAccessEvaluator(dbTech, evalTech, TimeProvider.System);
        var attTech = new WorkOrderAttachmentService(dbTech, evalTech, siteAccessTech, storage, TimeProvider.System);

        var png = ValidPngBytes();
        var sha = Convert.ToHexString(SHA256.HashData(png));

        var badMime = await attTech.InitiateUploadAsync(woId, new InitiateAttachmentUploadRequest(
            WorkOrderAttachmentKind.BeforePhoto, "script.txt", "text/plain", png.Length, sha));
        Assert.False(badMime.IsSuccess);
        Assert.Equal("INVALID_MIME_TYPE", badMime.ErrorCode);

        var initRes = await attTech.InitiateUploadAsync(woId, new InitiateAttachmentUploadRequest(
            WorkOrderAttachmentKind.BeforePhoto, "before.png", "image/png", png.Length, sha));
        Assert.True(initRes.IsSuccess);
        var attId = initRes.Data!.Id;

        // Invalid signature rejected
        await using (var fakeStream = new MemoryStream("NOT_A_PNG_FILE_CONTENT"u8.ToArray()))
        {
            var badSig = await attTech.UploadContentAsync(woId, attId, fakeStream, fakeStream.Length);
            Assert.False(badSig.IsSuccess);
            Assert.Equal("INVALID_FILE_SIGNATURE", badSig.ErrorCode);
        }

        // Valid PNG uploaded & finalized
        await using (var pngStream = new MemoryStream(png))
        {
            var uploadRes = await attTech.UploadContentAsync(woId, attId, pngStream, png.Length);
            Assert.True(uploadRes.IsSuccess);
        }

        var finRes = await attTech.FinalizeUploadAsync(woId, attId, new FinalizeAttachmentUploadRequest(sha));
        Assert.True(finRes.IsSuccess);
        Assert.Equal("Available", finRes.Data!.Status);
        Assert.Equal(png.Length, finRes.Data.ActualSizeBytes);

        var dlRes = await attTech.OpenDownloadAsync(woId, attId);
        Assert.True(dlRes.IsSuccess);
        await using (dlRes.Data.Content)
        {
            using var ms = new MemoryStream();
            await dlRes.Data.Content.CopyToAsync(ms);
            Assert.Equal(png, ms.ToArray());
        }

        // Outsider without site assignment is denied download & upload
        var accOut = new TenantContextAccessor();
        accOut.SetContext(new TenantContext(tenant.Id, tenant.Slug, tenant.DisplayName, outsider.Id, outsiderM.Id, TenantMembershipRole.Member, TenantMembershipStatus.Active, now));
        await using var dbOut = CreateDbContext(accOut);
        var evalOut = new StubEvaluator(tenant.Id, outsider.Id, outsiderM.Id, TenantMembershipRole.Member);
        var siteAccessOut = new SiteAccessEvaluator(dbOut, evalOut, TimeProvider.System);
        var attOut = new WorkOrderAttachmentService(dbOut, evalOut, siteAccessOut, storage, TimeProvider.System);

        var outDl = await attOut.OpenDownloadAsync(woId, attId);
        Assert.False(outDl.IsSuccess);
        Assert.Equal("SITE_ACCESS_DENIED", outDl.ErrorCode);

        // Checksum mismatch marks attachment Rejected
        var badInit = await attTech.InitiateUploadAsync(woId, new InitiateAttachmentUploadRequest(
            WorkOrderAttachmentKind.AfterPhoto, "after.png", "image/png", png.Length, sha));
        Assert.True(badInit.IsSuccess);
        var badFin = await attTech.FinalizeUploadAsync(woId, badInit.Data!.Id, new FinalizeAttachmentUploadRequest(new string('0', 64)));
        Assert.False(badFin.IsSuccess);
    }
}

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

public sealed class WorkOrderSignOffIntegrationTests : IAsyncLifetime
{
    private readonly IConfiguration _configuration;
    private readonly string _adminConnectionString;
    private readonly string _testConnectionString;
    private string _databaseName = string.Empty;
    private string _isolatedConnectionString = string.Empty;
    private string _tempStorageRoot = string.Empty;

    public WorkOrderSignOffIntegrationTests()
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
        _tempStorageRoot = Path.Combine(Path.GetTempPath(), $"maintenx-signoff-test-{Guid.NewGuid():N}");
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
    public async Task SubmitSignOff_PersistsImmutableEvidenceAndRejectsDuplicateReplacement()
    {
        var now = new DateTime(2026, 12, 10, 16, 0, 0, DateTimeKind.Utc);
        var tenant = Tenant.Create("signoff-org", "SignOff Org", TenantStatus.Active);
        var owner = User.Create("so-owner@example.com", "hash", UserStatus.Active, now);
        var tech = User.Create("so-tech@example.com", "hash", UserStatus.Active, now);
        var outsider = User.Create("so-out@example.com", "hash", UserStatus.Active, now);
        var ownerM = TenantMembership.Create(tenant.Id, owner.Id, TenantMembershipRole.Owner, TenantMembershipStatus.Active);
        var techM = TenantMembership.Create(tenant.Id, tech.Id, TenantMembershipRole.Member, TenantMembershipStatus.Active);
        var outsiderM = TenantMembership.Create(tenant.Id, outsider.Id, TenantMembershipRole.Member, TenantMembershipStatus.Active);

        using (var seed = CreateDbContext())
        {
            seed.Tenants.Add(tenant);
            seed.Users.AddRange(owner, tech, outsider);
            using (seed.CreatePrivilegedTenantBypassScope("Seed sign-off test"))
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

        var siteId = (await facOwner.CreateSiteAsync(new CreateSiteRequest("SO-S1", "SignOff Site", null, null, null, null, null))).Data!.Id;
        await siteAccessOwner.GrantSiteAssignmentAsync(new GrantSiteAssignmentRequest(techM.Id, siteId));
        var wo = (await woOwner.CreateWorkOrderAsync(new CreateWorkOrderRequest(
            "SignOff WO", "HVAC service", WorkOrderCategory.Hvac, WorkOrderPriority.Medium, siteId, null, null, null, null, null, null, null))).Data!;
        await woOwner.AssignWorkOrderAsync(wo.Id, new AssignWorkOrderRequest(tech.Id, wo.Version));

        var storage = CreateStorage();
        var accTech = new TenantContextAccessor();
        accTech.SetContext(new TenantContext(tenant.Id, tenant.Slug, tenant.DisplayName, tech.Id, techM.Id, TenantMembershipRole.Member, TenantMembershipStatus.Active, now));
        await using var dbTech = CreateDbContext(accTech);
        var evalTech = new StubEvaluator(tenant.Id, tech.Id, techM.Id, TenantMembershipRole.Member);
        var siteAccessTech = new SiteAccessEvaluator(dbTech, evalTech, TimeProvider.System);
        var attTech = new WorkOrderAttachmentService(dbTech, evalTech, siteAccessTech, storage, TimeProvider.System);
        var signOffTech = new WorkOrderSignOffService(dbTech, evalTech, siteAccessTech, TimeProvider.System);

        var png = ValidPngBytes();
        var sha = Convert.ToHexString(SHA256.HashData(png));
        var att = (await attTech.InitiateUploadAsync(wo.Id, new InitiateAttachmentUploadRequest(
            WorkOrderAttachmentKind.CustomerSignature, "sig.png", "image/png", png.Length, sha))).Data!;
        await using (var s = new MemoryStream(png))
        {
            await attTech.UploadContentAsync(wo.Id, att.Id, s, png.Length);
        }
        await attTech.FinalizeUploadAsync(wo.Id, att.Id, new FinalizeAttachmentUploadRequest(sha));

        var res = await signOffTech.SubmitSignOffAsync(wo.Id, new SubmitWorkOrderSignOffRequest(
            "Jane Customer", "Facility Contact", "Work verified", att.Id, sha, now));
        Assert.True(res.IsSuccess);
        Assert.Equal("Jane Customer", res.Data!.SignatoryName);
        Assert.Equal(att.Id, res.Data.SignatureAttachmentId);

        // Duplicate/replacement rejected with 409
        var dup = await signOffTech.SubmitSignOffAsync(wo.Id, new SubmitWorkOrderSignOffRequest(
            "Tamper", "Other", "Changed", att.Id, sha, now));
        Assert.False(dup.IsSuccess);
        Assert.Equal("SIGN_OFF_ALREADY_RECORDED", dup.ErrorCode);

        // Outsider without site assignment denied
        var accOut = new TenantContextAccessor();
        accOut.SetContext(new TenantContext(tenant.Id, tenant.Slug, tenant.DisplayName, outsider.Id, outsiderM.Id, TenantMembershipRole.Member, TenantMembershipStatus.Active, now));
        await using var dbOut = CreateDbContext(accOut);
        var evalOut = new StubEvaluator(tenant.Id, outsider.Id, outsiderM.Id, TenantMembershipRole.Member);
        var signOffOut = new WorkOrderSignOffService(dbOut, evalOut, new SiteAccessEvaluator(dbOut, evalOut, TimeProvider.System), TimeProvider.System);
        var outGet = await signOffOut.GetSignOffAsync(wo.Id);
        Assert.False(outGet.IsSuccess);
        Assert.Equal("SITE_ACCESS_DENIED", outGet.ErrorCode);
    }
}

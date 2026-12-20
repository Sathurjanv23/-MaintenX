namespace MaintenX.IntegrationTests;

using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using MaintenX.Api.Application.Auth.Contracts;
using MaintenX.Api.Application.Facilities.Contracts;
using MaintenX.Api.Application.Vendors.Contracts;
using MaintenX.Api.Application.WorkOrders.Contracts;
using MaintenX.Api.Domain.Tenants;
using MaintenX.Api.Domain.Vendors;
using MaintenX.Api.Domain.WorkOrders;
using MaintenX.Api.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Xunit;

public sealed class VendorHttpApiIntegrationTests : IAsyncLifetime
{
    private readonly IConfiguration _configuration;
    private readonly string _adminConnectionString;
    private readonly string _testConnectionString;
    private string _databaseName = string.Empty;
    private string _isolatedConnectionString = string.Empty;
    private WebApplicationFactory<Program> _factory = null!;
    private HttpClient _client = null!;

    public VendorHttpApiIntegrationTests()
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
                var options = new DbContextOptionsBuilder<MaintenXDbContext>().UseNpgsql(conn).Options;
                using var context = new MaintenXDbContext(options);
                await context.Database.MigrateAsync();
            });

        _databaseName = dbName;
        _isolatedConnectionString = connStr;
        _factory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder =>
            {
                builder.UseEnvironment("Development");
                builder.UseSetting("ConnectionStrings:DefaultConnection", _isolatedConnectionString);
                builder.ConfigureAppConfiguration((_, config) =>
                {
                    config.AddInMemoryCollection(new Dictionary<string, string?>
                    {
                        ["ConnectionStrings:DefaultConnection"] = _isolatedConnectionString,
                        ["TrustedProxies:KnownProxies:0"] = "127.0.0.1",
                        ["TrustedProxies:KnownProxies:1"] = "::1",
                        ["TrustedProxies:ForwardLimit"] = "1"
                    });
                });
            });
        _client = _factory.CreateClient();
        _client.DefaultRequestHeaders.Add("X-Forwarded-For", "127.0.0.1");
    }

    public async Task DisposeAsync()
    {
        _client?.Dispose();
        if (_factory is not null) await _factory.DisposeAsync();
        if (!string.IsNullOrWhiteSpace(_databaseName))
        {
            await TestDatabaseGuard.DropDatabaseSafelyAsync(_databaseName, _adminConnectionString);
        }
    }

    private MaintenXDbContext CreateDbContext() =>
        new(new DbContextOptionsBuilder<MaintenXDbContext>().UseNpgsql(_isolatedConnectionString).Options);

    private async Task<(string Token, Guid UserId)> RegisterAndLoginAsync(string email)
    {
        var reg = await _client.PostAsJsonAsync("/api/v1/auth/register", new RegisterRequest(email, "Str0ng!VendorPass123"));
        reg.EnsureSuccessStatusCode();
        var loginRes = await _client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(email, "Str0ng!VendorPass123"));
        loginRes.EnsureSuccessStatusCode();
        var body = await loginRes.Content.ReadFromJsonAsync<LoginResponse>();
        using var db = CreateDbContext();
        var user = await db.Users.SingleAsync(u => u.Email == email);
        return (body!.AccessToken, user.Id);
    }

    [Fact]
    public async Task VendorPortal_EnforcesStrictIsolation_ScopedAccess_And_ImmediateRevocation()
    {
        var (ownerToken, ownerId) = await RegisterAndLoginAsync($"vnd.own.{Guid.NewGuid():N}@maintenx.test");
        var (vendorAToken, vendorAUserId) = await RegisterAndLoginAsync($"vnd.a.{Guid.NewGuid():N}@maintenx.test");
        var (vendorBToken, vendorBUserId) = await RegisterAndLoginAsync($"vnd.b.{Guid.NewGuid():N}@maintenx.test");

        Guid tenantId;
        using (var db = CreateDbContext())
        {
            using var bypass = db.CreatePrivilegedTenantBypassScope("Seed vendor HTTP test");
            var tenant = Tenant.Create("vnd-http", "Vendor HTTP Org", TenantStatus.Active);
            db.Tenants.Add(tenant);
            db.TenantMemberships.Add(TenantMembership.Create(tenant.Id, ownerId, TenantMembershipRole.Owner, TenantMembershipStatus.Active));
            await db.SaveChangesAsync();
            tenantId = tenant.Id;
        }

        _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        _client.DefaultRequestHeaders.Add("X-Tenant-Id", tenantId.ToString());

        var site = await (await _client.PostAsJsonAsync("/api/v1/sites", new CreateSiteRequest("VND-S1", "Site 1")))
            .Content.ReadFromJsonAsync<SiteResponse>();
        var wo1 = await (await _client.PostAsJsonAsync("/api/v1/work-orders",
            new CreateWorkOrderRequest("Chiller repair", "External HVAC", WorkOrderCategory.Hvac, WorkOrderPriority.High, site!.Id)))
            .Content.ReadFromJsonAsync<WorkOrderResponse>();
        var wo2 = await (await _client.PostAsJsonAsync("/api/v1/work-orders",
            new CreateWorkOrderRequest("Panel inspection", "External Electrical", WorkOrderCategory.Electrical, WorkOrderPriority.Medium, site.Id)))
            .Content.ReadFromJsonAsync<WorkOrderResponse>();

        var vA = await (await _client.PostAsJsonAsync("/api/v1/vendors",
            new CreateVendorRequest("APEX-HVAC", "Apex HVAC", "HVAC", "ops@apex.test"))).Content.ReadFromJsonAsync<VendorDto>();
        var vB = await (await _client.PostAsJsonAsync("/api/v1/vendors",
            new CreateVendorRequest("VOLT-ELEC", "Volt Electrical", "Electrical", "ops@volt.test"))).Content.ReadFromJsonAsync<VendorDto>();

        var grantA = await (await _client.PostAsJsonAsync($"/api/v1/vendors/{vA!.Id}/contacts",
            new GrantVendorContactRequest(vendorAUserId, DateTime.UtcNow.AddDays(7)))).Content.ReadFromJsonAsync<VendorContactGrantDto>();
        await _client.PostAsJsonAsync($"/api/v1/vendors/{vB!.Id}/contacts",
            new GrantVendorContactRequest(vendorBUserId, DateTime.UtcNow.AddDays(7)));

        var assignA = await (await _client.PostAsJsonAsync($"/api/v1/vendors/{vA.Id}/assignments",
            new AssignWorkOrderToVendorRequest(wo1!.Id, 500m))).Content.ReadFromJsonAsync<VendorAssignmentDto>();
        await _client.PostAsJsonAsync($"/api/v1/vendors/{vB.Id}/assignments",
            new AssignWorkOrderToVendorRequest(wo2!.Id, 300m));

        // External Vendor A has NO TenantMembership -> tenant middleware returns 404 NotFound (anti-enumeration)
        _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", vendorAToken);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync("/api/v1/work-orders")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync("/api/v1/vendors")).StatusCode);

        // Vendor A sees ONLY its own assignment
        var listA = await (await _client.GetAsync("/api/v1/vendor-portal/assignments")).Content.ReadFromJsonAsync<List<VendorAssignmentDto>>();
        Assert.Single(listA!);
        Assert.Equal(assignA!.Id, listA![0].Id);

        // Vendor B cannot acknowledge Vendor A's assignment
        _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", vendorBToken);
        var crossAck = await _client.PostAsJsonAsync($"/api/v1/vendor-portal/assignments/{assignA.Id}/acknowledge", new VendorPortalActionRequest("Hijack"));
        Assert.Equal(HttpStatusCode.NotFound, crossAck.StatusCode);

        // Vendor A acknowledges, starts, and completes with invoice
        _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", vendorAToken);
        Assert.Equal(HttpStatusCode.OK, (await _client.PostAsJsonAsync($"/api/v1/vendor-portal/assignments/{assignA.Id}/acknowledge", new VendorPortalActionRequest("Accepted"))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await _client.PostAsJsonAsync($"/api/v1/vendor-portal/assignments/{assignA.Id}/start", new VendorPortalActionRequest("On site"))).StatusCode);
        var compRes = await _client.PostAsJsonAsync($"/api/v1/vendor-portal/assignments/{assignA.Id}/complete",
            new VendorPortalCompleteRequest("INV-9001", 525m, "Completed repair"));
        Assert.Equal(HttpStatusCode.OK, compRes.StatusCode);
        var completed = await compRes.Content.ReadFromJsonAsync<VendorAssignmentDto>();
        Assert.Equal(VendorAssignmentStatus.Completed, completed!.Status);
        Assert.Equal("INV-9001", completed.InvoiceReference);

        // Owner revokes Vendor A's grant -> Vendor A immediately loses portal access
        _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        Assert.Equal(HttpStatusCode.OK, (await _client.PostAsync($"/api/v1/vendors/contacts/{grantA!.Id}/revoke", null)).StatusCode);

        _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", vendorAToken);
        Assert.Equal(HttpStatusCode.Forbidden, (await _client.GetAsync("/api/v1/vendor-portal/assignments")).StatusCode);
    }
}

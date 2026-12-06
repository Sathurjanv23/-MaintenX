namespace MaintenX.IntegrationTests;

using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using MaintenX.Api.Application.Auth.Contracts;
using MaintenX.Api.Application.Facilities.Contracts;
using MaintenX.Api.Application.WorkOrders.Contracts;
using MaintenX.Api.Application.WorkOrders.Services;
using MaintenX.Api.Domain.Tenants;
using MaintenX.Api.Domain.WorkOrders;
using MaintenX.Api.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Xunit;

public sealed class WorkOrdersHttpApiIntegrationTests : IAsyncLifetime
{
    private readonly IConfiguration _configuration;
    private readonly string _adminConnectionString;
    private readonly string _testConnectionString;
    private string _databaseName = string.Empty;
    private string _isolatedConnectionString = string.Empty;
    private WebApplicationFactory<Program> _factory = null!;
    private HttpClient _client = null!;

    public WorkOrdersHttpApiIntegrationTests()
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
        var reg = await _client.PostAsJsonAsync("/api/v1/auth/register", new RegisterRequest(email, "Str0ng!WorkOrderPass123"));
        reg.EnsureSuccessStatusCode();
        var loginRes = await _client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(email, "Str0ng!WorkOrderPass123"));
        loginRes.EnsureSuccessStatusCode();
        var body = await loginRes.Content.ReadFromJsonAsync<LoginResponse>();
        using var db = CreateDbContext();
        var user = await db.Users.SingleAsync(u => u.Email == email);
        return (body!.AccessToken, user.Id);
    }

    [Fact]
    public async Task WorkOrderEndpoints_EnforceAuthRbacSiteAccessLifecycleAndIsolation()
    {
        var unauth = await _client.GetAsync("/api/v1/work-orders");
        Assert.Equal(HttpStatusCode.Unauthorized, unauth.StatusCode);

        var (ownerToken, ownerId) = await RegisterAndLoginAsync($"wo.own.{Guid.NewGuid():N}@maintenx.test");
        var (techToken, techId) = await RegisterAndLoginAsync($"wo.tech.{Guid.NewGuid():N}@maintenx.test");
        var (otherToken, otherId) = await RegisterAndLoginAsync($"wo.oth.{Guid.NewGuid():N}@maintenx.test");

        Guid tenantAId, tenantBId, techMembershipId;
        using (var db = CreateDbContext())
        {
            using var bypass = db.CreatePrivilegedTenantBypassScope("Seed tenants and memberships");
            var tenantA = Tenant.Create("wo-http-a", "WO HTTP A", TenantStatus.Active);
            var tenantB = Tenant.Create("wo-http-b", "WO HTTP B", TenantStatus.Active);
            db.Tenants.AddRange(tenantA, tenantB);
            var ownerM = TenantMembership.Create(tenantA.Id, ownerId, TenantMembershipRole.Owner, TenantMembershipStatus.Active);
            var techM = TenantMembership.Create(tenantA.Id, techId, TenantMembershipRole.Member, TenantMembershipStatus.Active);
            var otherM = TenantMembership.Create(tenantB.Id, otherId, TenantMembershipRole.Owner, TenantMembershipStatus.Active);
            db.TenantMemberships.AddRange(ownerM, techM, otherM);
            await db.SaveChangesAsync();
            tenantAId = tenantA.Id;
            tenantBId = tenantB.Id;
            techMembershipId = techM.Id;
        }

        // Owner creates site
        _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        _client.DefaultRequestHeaders.Add("X-Tenant-Id", tenantAId.ToString());
        var siteRes = await _client.PostAsJsonAsync("/api/v1/sites", new CreateSiteRequest("HQ", "Headquarters"));
        siteRes.EnsureSuccessStatusCode();
        var site = await siteRes.Content.ReadFromJsonAsync<SiteResponse>();

        // Tech without site assignment cannot create work order at site
        _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", techToken);
        var deniedCreate = await _client.PostAsJsonAsync("/api/v1/work-orders", new CreateWorkOrderRequest(
            "Broken light", "Hallway light out", WorkOrderCategory.Electrical, WorkOrderPriority.Medium, site!.Id));
        Assert.Equal(HttpStatusCode.Forbidden, deniedCreate.StatusCode);

        // Owner grants site assignment to tech
        _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        var grantRes = await _client.PostAsJsonAsync("/api/v1/site-assignments", new GrantSiteAssignmentRequest(techMembershipId, site.Id));
        Assert.Equal(HttpStatusCode.Created, grantRes.StatusCode);

        // Tech now creates work order
        _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", techToken);
        var createRes = await _client.PostAsJsonAsync("/api/v1/work-orders", new CreateWorkOrderRequest(
            "Broken light", "Hallway light out", WorkOrderCategory.Electrical, WorkOrderPriority.Medium, site.Id));
        Assert.Equal(HttpStatusCode.Created, createRes.StatusCode);
        var wo = await createRes.Content.ReadFromJsonAsync<WorkOrderResponse>();
        Assert.Equal("WO-000001", wo!.ReferenceNumber);

        // Owner triages and assigns to tech
        _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        var assignRes = await _client.PostAsJsonAsync($"/api/v1/work-orders/{wo.Id}/assign", new AssignWorkOrderRequest(techId, wo.Version));
        Assert.Equal(HttpStatusCode.OK, assignRes.StatusCode);
        var assigned = await assignRes.Content.ReadFromJsonAsync<WorkOrderResponse>();

        // Tech starts & completes
        _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", techToken);
        var startRes = await _client.PostAsJsonAsync($"/api/v1/work-orders/{wo.Id}/start", new WorkOrderActionVersionRequest(assigned!.Version));
        Assert.Equal(HttpStatusCode.OK, startRes.StatusCode);
        var started = await startRes.Content.ReadFromJsonAsync<WorkOrderResponse>();

        var compRes = await _client.PostAsJsonAsync($"/api/v1/work-orders/{wo.Id}/complete",
            new SubmitWorkOrderResolutionRequest("Replaced ballast", 45, 75m, 30m, started!.Version));
        Assert.Equal(HttpStatusCode.OK, compRes.StatusCode);
        var completed = await compRes.Content.ReadFromJsonAsync<WorkOrderResponse>();

        // Stale expectedVersion rejected with 409 Conflict
        var staleRes = await _client.PostAsJsonAsync($"/api/v1/work-orders/{wo.Id}/complete",
            new SubmitWorkOrderResolutionRequest("Stale", 10, 10m, 0m, 1));
        Assert.Equal(HttpStatusCode.Conflict, staleRes.StatusCode);

        // Owner verifies & closes
        _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        var verifyRes = await _client.PostAsJsonAsync($"/api/v1/work-orders/{wo.Id}/verify",
            new VerifyWorkOrderRequest(completed!.Version, "Looks good"));
        Assert.Equal(HttpStatusCode.OK, verifyRes.StatusCode);

        // Cross-tenant GET returns 404
        _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", otherToken);
        _client.DefaultRequestHeaders.Remove("X-Tenant-Id");
        _client.DefaultRequestHeaders.Add("X-Tenant-Id", tenantBId.ToString());
        var crossGet = await _client.GetAsync($"/api/v1/work-orders/{wo.Id}");
        Assert.Equal(HttpStatusCode.NotFound, crossGet.StatusCode);
    }
}

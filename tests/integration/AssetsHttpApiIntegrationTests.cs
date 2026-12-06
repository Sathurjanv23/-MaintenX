namespace MaintenX.IntegrationTests;

using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using MaintenX.Api.Application.Assets.Contracts;
using MaintenX.Api.Application.Auth.Contracts;
using MaintenX.Api.Application.Facilities.Contracts;
using MaintenX.Api.Domain.Assets;
using MaintenX.Api.Domain.Tenants;
using MaintenX.Api.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Xunit;

public sealed class AssetsHttpApiIntegrationTests : IAsyncLifetime
{
    private readonly IConfiguration _configuration;
    private readonly string _adminConnectionString;
    private readonly string _testConnectionString;
    private string _databaseName = string.Empty;
    private string _isolatedConnectionString = string.Empty;
    private WebApplicationFactory<Program> _factory = null!;
    private HttpClient _client = null!;

    public AssetsHttpApiIntegrationTests()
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

    private async Task<(string AccessToken, Guid TenantId)> RegisterAndCreateActiveTenantAsync(string email, string slug)
    {
        var regRes = await _client.PostAsJsonAsync("/api/v1/auth/register", new RegisterRequest(email, "Str0ng!AssetPass123"));
        regRes.EnsureSuccessStatusCode();

        var loginRes = await _client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(email, "Str0ng!AssetPass123"));
        loginRes.EnsureSuccessStatusCode();
        var login = await loginRes.Content.ReadFromJsonAsync<LoginResponse>();

        Guid tenantId;
        using (var db = CreateDbContext())
        {
            using var bypass = db.CreatePrivilegedTenantBypassScope("Seed tenant and membership for HTTP test");
            var user = await db.Users.SingleAsync(u => u.Email == email);
            var tenant = Tenant.Create(slug, $"Org {slug}", TenantStatus.Active);
            db.Tenants.Add(tenant);
            db.TenantMemberships.Add(TenantMembership.Create(tenant.Id, user.Id, TenantMembershipRole.Owner, TenantMembershipStatus.Active));
            await db.SaveChangesAsync();
            tenantId = tenant.Id;
        }

        return (login!.AccessToken, tenantId);
    }

    [Fact]
    public async Task AssetEndpoints_EnforceAuthRbacLifecycleAndTenantIsolation()
    {
        // Unauthenticated requests rejected with 401
        var unauth = await _client.GetAsync("/api/v1/assets");
        Assert.Equal(HttpStatusCode.Unauthorized, unauth.StatusCode);

        var (ownerToken, tenantAId) = await RegisterAndCreateActiveTenantAsync("owner-a@maintenx.test", "ast-http-a");
        _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        _client.DefaultRequestHeaders.Add("X-Tenant-Id", tenantAId.ToString());

        // Create site & category
        var siteRes = await _client.PostAsJsonAsync("/api/v1/sites", new CreateSiteRequest("HQ", "Headquarters"));
        siteRes.EnsureSuccessStatusCode();
        var site = await siteRes.Content.ReadFromJsonAsync<SiteResponse>();

        var catRes = await _client.PostAsJsonAsync("/api/v1/asset-categories", new CreateAssetCategoryRequest("HVAC", "HVAC Systems"));
        Assert.True(catRes.StatusCode == HttpStatusCode.Created, $"Expected 201, got {(int)catRes.StatusCode}: {await catRes.Content.ReadAsStringAsync()}");
        var cat = await catRes.Content.ReadFromJsonAsync<AssetCategoryResponse>();

        // Create asset
        var createAssetRes = await _client.PostAsJsonAsync("/api/v1/assets", new CreateAssetRequest(
            cat!.Id, "chiller-100", "Rooftop Chiller", site!.Id, Manufacturer: "Trane"));
        Assert.True(createAssetRes.StatusCode == HttpStatusCode.Created, $"Expected 201, got {(int)createAssetRes.StatusCode}: {await createAssetRes.Content.ReadAsStringAsync()}");
        var asset = await createAssetRes.Content.ReadFromJsonAsync<AssetResponse>();
        Assert.Equal("CHILLER-100", asset!.AssetTag);

        // Tag lookup
        var byTagRes = await _client.GetAsync("/api/v1/assets/by-tag/chiller-100");
        Assert.Equal(HttpStatusCode.OK, byTagRes.StatusCode);

        // Status transition & history
        var statusRes = await _client.PostAsJsonAsync($"/api/v1/assets/{asset.Id}/status",
            new ChangeAssetStatusRequest(AssetStatus.UnderMaintenance, asset.Version, "Filter replacement"));
        Assert.Equal(HttpStatusCode.OK, statusRes.StatusCode);
        var updated = await statusRes.Content.ReadFromJsonAsync<AssetResponse>();
        Assert.Equal(2, updated!.Version);

        // Stale version rejected with 409 Conflict
        var staleRes = await _client.PostAsJsonAsync($"/api/v1/assets/{asset.Id}/archive",
            new AssetLifecycleActionRequest(1, "Stale"));
        Assert.Equal(HttpStatusCode.Conflict, staleRes.StatusCode);

        // History endpoint returns 2 events
        var histRes = await _client.GetAsync($"/api/v1/assets/{asset.Id}/history");
        Assert.Equal(HttpStatusCode.OK, histRes.StatusCode);
        var hist = await histRes.Content.ReadFromJsonAsync<PagedResult<AssetLifecycleHistoryResponse>>();
        Assert.Equal(2, hist!.TotalCount);

        // Cross-tenant access denied
        var (otherToken, tenantBId) = await RegisterAndCreateActiveTenantAsync("owner-b@maintenx.test", "ast-http-b");
        _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", otherToken);
        _client.DefaultRequestHeaders.Remove("X-Tenant-Id");
        _client.DefaultRequestHeaders.Add("X-Tenant-Id", tenantBId.ToString());

        var crossGet = await _client.GetAsync($"/api/v1/assets/{asset.Id}");
        Assert.Equal(HttpStatusCode.NotFound, crossGet.StatusCode);
    }
}

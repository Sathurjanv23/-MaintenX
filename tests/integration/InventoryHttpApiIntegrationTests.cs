namespace MaintenX.IntegrationTests;

using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using MaintenX.Api.Application.Auth.Contracts;
using MaintenX.Api.Application.Authorization.Contracts;
using MaintenX.Api.Application.Facilities.Contracts;
using MaintenX.Api.Application.Inventory.Contracts;
using MaintenX.Api.Application.WorkOrders.Contracts;
using MaintenX.Api.Domain.Tenants;
using MaintenX.Api.Domain.WorkOrders;
using MaintenX.Api.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Xunit;

public sealed class InventoryHttpApiIntegrationTests : IAsyncLifetime
{
    private readonly IConfiguration _configuration;
    private readonly string _adminConnectionString;
    private readonly string _testConnectionString;
    private string _databaseName = string.Empty;
    private string _isolatedConnectionString = string.Empty;
    private WebApplicationFactory<Program> _factory = null!;
    private HttpClient _client = null!;

    public InventoryHttpApiIntegrationTests()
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
        var reg = await _client.PostAsJsonAsync("/api/v1/auth/register", new RegisterRequest(email, "Str0ng!InventoryPass123"));
        reg.EnsureSuccessStatusCode();
        var loginRes = await _client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(email, "Str0ng!InventoryPass123"));
        loginRes.EnsureSuccessStatusCode();
        var body = await loginRes.Content.ReadFromJsonAsync<LoginResponse>();
        using var db = CreateDbContext();
        var user = await db.Users.SingleAsync(u => u.Email == email);
        return (body!.AccessToken, user.Id);
    }

    [Fact]
    public async Task InventoryEndpoints_EnforceAuthRbacReceiptsAndWorkOrderConsumption()
    {
        var unauth = await _client.GetAsync("/api/v1/inventory/parts");
        Assert.Equal(HttpStatusCode.Unauthorized, unauth.StatusCode);

        var (ownerToken, ownerId) = await RegisterAndLoginAsync($"inv.own.{Guid.NewGuid():N}@maintenx.test");
        var (techToken, techId) = await RegisterAndLoginAsync($"inv.tech.{Guid.NewGuid():N}@maintenx.test");

        Guid tenantId, techMembershipId;
        using (var db = CreateDbContext())
        {
            using var bypass = db.CreatePrivilegedTenantBypassScope("Seed inventory HTTP test");
            var tenant = Tenant.Create("inv-http", "Inventory HTTP Org", TenantStatus.Active);
            db.Tenants.Add(tenant);
            var ownerM = TenantMembership.Create(tenant.Id, ownerId, TenantMembershipRole.Owner, TenantMembershipStatus.Active);
            var techM = TenantMembership.Create(tenant.Id, techId, TenantMembershipRole.Member, TenantMembershipStatus.Active);
            db.TenantMemberships.AddRange(ownerM, techM);
            await db.SaveChangesAsync();
            tenantId = tenant.Id;
            techMembershipId = techM.Id;
        }

        _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        _client.DefaultRequestHeaders.Add("X-Tenant-Id", tenantId.ToString());

        var siteRes = await _client.PostAsJsonAsync("/api/v1/sites", new CreateSiteRequest("INV-HQ", "Inventory HQ"));
        siteRes.EnsureSuccessStatusCode();
        var site = await siteRes.Content.ReadFromJsonAsync<SiteResponse>();

        await _client.PostAsJsonAsync("/api/v1/site-assignments", new GrantSiteAssignmentRequest(techMembershipId, site!.Id));

        var partRes = await _client.PostAsJsonAsync("/api/v1/inventory/parts",
            new CreateSparePartRequest("BELT-50", "Drive Belt", null, "EA", 18.50m, 3m));
        Assert.Equal(HttpStatusCode.Created, partRes.StatusCode);
        var part = await partRes.Content.ReadFromJsonAsync<SparePartDto>();

        var storeRes = await _client.PostAsJsonAsync("/api/v1/inventory/stores",
            new CreateInventoryStoreRequest(site.Id, "ST-HQ", "HQ Crib", null));
        Assert.Equal(HttpStatusCode.Created, storeRes.StatusCode);
        var store = await storeRes.Content.ReadFromJsonAsync<InventoryStoreDto>();

        var rcvRes = await _client.PostAsJsonAsync("/api/v1/inventory/movements/receive",
            new ReceiveStockRequest(store!.Id, part!.Id, 10m, null, "http-rcv-1", "Initial stock"));
        Assert.Equal(HttpStatusCode.Created, rcvRes.StatusCode);

        var woRes = await _client.PostAsJsonAsync("/api/v1/work-orders",
            new CreateWorkOrderRequest("Replace belt", "Belt worn", WorkOrderCategory.Mechanical, WorkOrderPriority.Medium, site.Id));
        woRes.EnsureSuccessStatusCode();
        var wo = await woRes.Content.ReadFromJsonAsync<WorkOrderResponse>();

        // Member can read inventory and reserve/consume parts on assigned site, but cannot create parts or receive stock
        _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", techToken);
        var techPartsRes = await _client.GetAsync("/api/v1/inventory/parts");
        Assert.Equal(HttpStatusCode.OK, techPartsRes.StatusCode);

        var forbiddenCreatePart = await _client.PostAsJsonAsync("/api/v1/inventory/parts",
            new CreateSparePartRequest("FORBID-1", "Forbidden", null, "EA", 1m, 0m));
        Assert.Equal(HttpStatusCode.Forbidden, forbiddenCreatePart.StatusCode);

        var reserveRes = await _client.PostAsJsonAsync($"/api/v1/work-orders/{wo!.Id}/parts/reserve",
            new ReserveWorkOrderPartRequest(store.Id, part.Id, 4m));
        Assert.Equal(HttpStatusCode.Created, reserveRes.StatusCode);
        var reservation = await reserveRes.Content.ReadFromJsonAsync<WorkOrderPartReservationDto>();

        var consumeRes = await _client.PostAsJsonAsync($"/api/v1/work-orders/{wo.Id}/parts/{reservation!.Id}/consume",
            new ConsumeWorkOrderPartRequest(2m, "http-cons-1", "Used 2 belts"));
        Assert.Equal(HttpStatusCode.OK, consumeRes.StatusCode);
        var consumed = await consumeRes.Content.ReadFromJsonAsync<WorkOrderPartReservationDto>();
        Assert.Equal(2m, consumed!.ConsumedQuantity);
        Assert.Equal(2m, consumed.RemainingQuantity);
    }
}

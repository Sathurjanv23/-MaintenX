namespace MaintenX.IntegrationTests;

using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using MaintenX.Api.Application.Auth.Contracts;
using MaintenX.Api.Application.Budgets.Contracts;
using MaintenX.Api.Application.Facilities.Contracts;
using MaintenX.Api.Application.Inventory.Contracts;
using MaintenX.Api.Application.WorkOrders.Contracts;
using MaintenX.Api.Application.WorkOrders.Services;
using MaintenX.Api.Domain.Budgets;
using MaintenX.Api.Domain.Tenants;
using MaintenX.Api.Domain.WorkOrders;
using MaintenX.Api.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Xunit;

public sealed class BudgetHttpApiIntegrationTests : IAsyncLifetime
{
    private readonly IConfiguration _configuration;
    private readonly string _adminConnectionString;
    private readonly string _testConnectionString;
    private string _databaseName = string.Empty;
    private string _isolatedConnectionString = string.Empty;
    private WebApplicationFactory<Program> _factory = null!;
    private HttpClient _client = null!;

    public BudgetHttpApiIntegrationTests()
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
        var reg = await _client.PostAsJsonAsync("/api/v1/auth/register", new RegisterRequest(email, "Str0ng!BudgetPass123"));
        reg.EnsureSuccessStatusCode();
        var loginRes = await _client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(email, "Str0ng!BudgetPass123"));
        loginRes.EnsureSuccessStatusCode();
        var body = await loginRes.Content.ReadFromJsonAsync<LoginResponse>();
        using var db = CreateDbContext();
        var user = await db.Users.SingleAsync(u => u.Email == email);
        return (body!.AccessToken, user.Id);
    }

    [Fact]
    public async Task BudgetEndpoints_EnforceRbacVarianceRevisionsConcurrencyAndTenantIsolation()
    {
        var unauth = await _client.GetAsync("/api/v1/budgets");
        Assert.Equal(HttpStatusCode.Unauthorized, unauth.StatusCode);

        var (ownerToken, ownerId) = await RegisterAndLoginAsync($"bdg.own.{Guid.NewGuid():N}@maintenx.test");
        var (techToken, techId) = await RegisterAndLoginAsync($"bdg.tech.{Guid.NewGuid():N}@maintenx.test");

        Guid tenantAId, tenantBId;
        using (var db = CreateDbContext())
        {
            using var bypass = db.CreatePrivilegedTenantBypassScope("Seed budget HTTP test");
            var tenantA = Tenant.Create("bdg-http-a", "Budget HTTP A", TenantStatus.Active);
            var tenantB = Tenant.Create("bdg-http-b", "Budget HTTP B", TenantStatus.Active);
            db.Tenants.AddRange(tenantA, tenantB);
            db.TenantMemberships.AddRange(
                TenantMembership.Create(tenantA.Id, ownerId, TenantMembershipRole.Owner, TenantMembershipStatus.Active),
                TenantMembership.Create(tenantA.Id, techId, TenantMembershipRole.Member, TenantMembershipStatus.Active),
                TenantMembership.Create(tenantB.Id, ownerId, TenantMembershipRole.Owner, TenantMembershipStatus.Active));
            await db.SaveChangesAsync();
            tenantAId = tenantA.Id;
            tenantBId = tenantB.Id;
        }

        // Member (technician) denied budget read & create
        _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", techToken);
        _client.DefaultRequestHeaders.Add("X-Tenant-Id", tenantAId.ToString());
        Assert.Equal(HttpStatusCode.Forbidden, (await _client.GetAsync("/api/v1/budgets")).StatusCode);

        // Owner creates Site, Part, Store, Stock, and Work Orders
        _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        var siteRes = await _client.PostAsJsonAsync("/api/v1/sites", new CreateSiteRequest("BDG-S1", "Budget Site 1"));
        siteRes.EnsureSuccessStatusCode();
        var site = await siteRes.Content.ReadFromJsonAsync<SiteResponse>();

        var now = DateTime.UtcNow;
        var periodStart = now.AddDays(-15);
        var periodEnd = now.AddDays(15);

        var createRes = await _client.PostAsJsonAsync("/api/v1/budgets", new CreateBudgetRequest(
            "FY26-HVAC", "HVAC Q4 Budget", site!.Id, WorkOrderCategory.Hvac, "CC-400",
            BudgetPeriodType.Quarterly, periodStart, periodEnd, "USD", 1000m, "Initial"));
        Assert.Equal(HttpStatusCode.Created, createRes.StatusCode);
        var budget = await createRes.Content.ReadFromJsonAsync<BudgetSummaryDto>();
        Assert.Equal(BudgetStatus.Draft, budget!.Status);

        // Duplicate code -> 409 Conflict
        var dupRes = await _client.PostAsJsonAsync("/api/v1/budgets", new CreateBudgetRequest(
            "FY26-HVAC", "Duplicate", site.Id, WorkOrderCategory.Hvac, null,
            BudgetPeriodType.Quarterly, periodStart, periodEnd, "USD", 500m, null));
        Assert.Equal(HttpStatusCode.Conflict, dupRes.StatusCode);

        // Activate budget
        var actRes = await _client.PostAsJsonAsync($"/api/v1/budgets/{budget.Id}/activate",
            new BudgetLifecycleActionRequest("Approved by finance", budget.Version));
        Assert.Equal(HttpStatusCode.OK, actRes.StatusCode);
        budget = await actRes.Content.ReadFromJsonAsync<BudgetSummaryDto>();
        Assert.Equal(BudgetStatus.Active, budget!.Status);

        // Create spare part, store, receive 10 units @ $25
        var part = await (await _client.PostAsJsonAsync("/api/v1/inventory/parts",
            new CreateSparePartRequest("FAN-25", "Fan Motor", null, "EA", 25m, 1m))).Content.ReadFromJsonAsync<SparePartDto>();
        var store = await (await _client.PostAsJsonAsync("/api/v1/inventory/stores",
            new CreateInventoryStoreRequest(site.Id, "ST-B1", "Store B1", null))).Content.ReadFromJsonAsync<InventoryStoreDto>();
        await _client.PostAsJsonAsync("/api/v1/inventory/movements/receive",
            new ReceiveStockRequest(store!.Id, part!.Id, 10m, null, "bdg-rcv-1", null));

        // WO1: Completed with $300 labor + 2 consumed parts ($50) = $350 actual
        var wo1 = await (await _client.PostAsJsonAsync("/api/v1/work-orders",
            new CreateWorkOrderRequest("Chiller motor", "Replace fan", WorkOrderCategory.Hvac, WorkOrderPriority.High, site.Id)))
            .Content.ReadFromJsonAsync<WorkOrderResponse>();
        var res1 = await (await _client.PostAsJsonAsync($"/api/v1/work-orders/{wo1!.Id}/parts/reserve",
            new ReserveWorkOrderPartRequest(store.Id, part.Id, 2m))).Content.ReadFromJsonAsync<WorkOrderPartReservationDto>();
        await _client.PostAsJsonAsync($"/api/v1/work-orders/{wo1.Id}/parts/{res1!.Id}/consume",
            new ConsumeWorkOrderPartRequest(2m, "bdg-cons-1", null));

        var wo1Reloaded = await (await _client.GetAsync($"/api/v1/work-orders/{wo1.Id}")).Content.ReadFromJsonAsync<WorkOrderResponse>();
        var assignRes = await _client.PostAsJsonAsync($"/api/v1/work-orders/{wo1.Id}/assign", new AssignWorkOrderRequest(ownerId, wo1Reloaded!.Version));
        assignRes.EnsureSuccessStatusCode();
        wo1Reloaded = await (await _client.GetAsync($"/api/v1/work-orders/{wo1.Id}")).Content.ReadFromJsonAsync<WorkOrderResponse>();
        var startRes = await _client.PostAsJsonAsync($"/api/v1/work-orders/{wo1.Id}/start", new WorkOrderActionVersionRequest(wo1Reloaded!.Version));
        startRes.EnsureSuccessStatusCode();
        wo1Reloaded = await (await _client.GetAsync($"/api/v1/work-orders/{wo1.Id}")).Content.ReadFromJsonAsync<WorkOrderResponse>();
        var resSubmit = await _client.PostAsJsonAsync($"/api/v1/work-orders/{wo1.Id}/resolution",
            new SubmitWorkOrderResolutionRequest("Replaced motor", 120, 300m, 0m, wo1Reloaded!.Version));
        resSubmit.EnsureSuccessStatusCode();

        // WO2: Active with 4 reserved units ($100 committed)
        var wo2 = await (await _client.PostAsJsonAsync("/api/v1/work-orders",
            new CreateWorkOrderRequest("Air handler", "Reserve fan", WorkOrderCategory.Hvac, WorkOrderPriority.Medium, site.Id)))
            .Content.ReadFromJsonAsync<WorkOrderResponse>();
        await _client.PostAsJsonAsync($"/api/v1/work-orders/{wo2!.Id}/parts/reserve",
            new ReserveWorkOrderPartRequest(store.Id, part.Id, 4m));

        // WO3: Cancelled (must be excluded from actuals and commitments)
        var wo3 = await (await _client.PostAsJsonAsync("/api/v1/work-orders",
            new CreateWorkOrderRequest("Cancelled WO", "Ignore me", WorkOrderCategory.Hvac, WorkOrderPriority.Low, site.Id)))
            .Content.ReadFromJsonAsync<WorkOrderResponse>();
        await _client.PostAsJsonAsync($"/api/v1/work-orders/{wo3!.Id}/parts/reserve",
            new ReserveWorkOrderPartRequest(store.Id, part.Id, 2m));
        await _client.PostAsJsonAsync($"/api/v1/work-orders/{wo3.Id}/cancel",
            new WorkOrderReasonRequest(wo3.Version, "Not needed"));

        var detail = await (await _client.GetAsync($"/api/v1/budgets/{budget.Id}")).Content.ReadFromJsonAsync<BudgetSummaryDto>();
        Assert.Equal(350m, detail!.ActualAmount);
        Assert.Equal(100m, detail.CommittedAmount);
        Assert.Equal(650m, detail.RemainingAgainstActual);
        Assert.Equal(550m, detail.RemainingIncludingCommitted);
        Assert.Equal(35.00m, detail.UtilizationPercent);

        // Update target + stale version check
        var stalePut = await _client.PutAsJsonAsync($"/api/v1/budgets/{budget.Id}",
            new UpdateBudgetTargetRequest(1500m, null, null, "Stale", 1));
        Assert.Equal(HttpStatusCode.Conflict, stalePut.StatusCode);

        var okPut = await _client.PutAsJsonAsync($"/api/v1/budgets/{budget.Id}",
            new UpdateBudgetTargetRequest(1500m, null, "Expanded", "Scope added", detail.Version));
        Assert.Equal(HttpStatusCode.OK, okPut.StatusCode);

        var revs = await (await _client.GetAsync($"/api/v1/budgets/{budget.Id}/revisions"))
            .Content.ReadFromJsonAsync<List<BudgetRevisionDto>>();
        Assert.Equal(2, revs!.Count);

        // Cross-tenant isolation -> 404
        _client.DefaultRequestHeaders.Remove("X-Tenant-Id");
        _client.DefaultRequestHeaders.Add("X-Tenant-Id", tenantBId.ToString());
        Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync($"/api/v1/budgets/{budget.Id}")).StatusCode);
    }
}

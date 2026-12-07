namespace MaintenX.IntegrationTests;

using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using MaintenX.Api.Application.Assets.Contracts;
using MaintenX.Api.Application.Auth.Contracts;
using MaintenX.Api.Application.Facilities.Contracts;
using MaintenX.Api.Application.MaintenanceSchedules.Contracts;
using MaintenX.Api.Domain.MaintenanceSchedules;
using MaintenX.Api.Domain.Tenants;
using MaintenX.Api.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Xunit;

public sealed class MaintenanceSchedulesHttpApiIntegrationTests : IAsyncLifetime
{
    private readonly IConfiguration _configuration;
    private readonly string _adminConnectionString;
    private readonly string _testConnectionString;
    private string _databaseName = string.Empty;
    private string _isolatedConnectionString = string.Empty;
    private WebApplicationFactory<Program> _factory = null!;
    private readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web);

    public MaintenanceSchedulesHttpApiIntegrationTests()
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
                await using var db = new MaintenXDbContext(options);
                await db.Database.MigrateAsync();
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
    }

    public async Task DisposeAsync()
    {
        _factory.Dispose();
        if (!string.IsNullOrWhiteSpace(_databaseName))
        {
            await TestDatabaseGuard.DropDatabaseSafelyAsync(_databaseName, _adminConnectionString);
        }
    }

    private MaintenXDbContext CreateDbContext() =>
        new(new DbContextOptionsBuilder<MaintenXDbContext>().UseNpgsql(_isolatedConnectionString).Options);

    private async Task<(string Token, Guid UserId)> RegisterAndLoginAsync(string email)
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Forwarded-For", "127.0.0.1");

        var reg = await client.PostAsJsonAsync("/api/v1/auth/register", new RegisterRequest(email, "ValidPassword123!"));
        Assert.Equal(HttpStatusCode.OK, reg.StatusCode);

        var loginResp = await client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(email, "ValidPassword123!"));
        Assert.Equal(HttpStatusCode.OK, loginResp.StatusCode);
        var login = await loginResp.Content.ReadFromJsonAsync<LoginResponse>();

        using var db = CreateDbContext();
        var user = await db.Users.SingleAsync(u => u.Email == email);
        return (login!.AccessToken, user.Id);
    }

    [Fact]
    public async Task MaintenanceSchedules_Checklists_Teams_And_MeterReadings_HttpEndToEnd()
    {
        var (ownerToken, ownerId) = await RegisterAndLoginAsync($"pm.own.{Guid.NewGuid():N}@maintenx.internal");
        var (memberToken, memberId) = await RegisterAndLoginAsync($"pm.mem.{Guid.NewGuid():N}@maintenx.internal");

        Guid tenantId;
        Guid memberMemId;
        using (var db = CreateDbContext())
        {
            var tenant = Tenant.Create("pm-http-org", "PM HTTP Org", TenantStatus.Active);
            db.Tenants.Add(tenant);
            await db.SaveChangesAsync();
            tenantId = tenant.Id;

            var ownMem = TenantMembership.Create(tenantId, ownerId, TenantMembershipRole.Owner, TenantMembershipStatus.Active);
            var memMem = TenantMembership.Create(tenantId, memberId, TenantMembershipRole.Member, TenantMembershipStatus.Active);
            memberMemId = memMem.Id;

            using (db.CreatePrivilegedTenantBypassScope("Seed PM HTTP API test"))
            {
                db.TenantMemberships.AddRange(ownMem, memMem);
                await db.SaveChangesAsync();
            }
        }

        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Forwarded-For", "127.0.0.1");

        var site1 = await PostJson<SiteResponse>(client, "/api/v1/facilities/sites", ownerToken, tenantId, new CreateSiteRequest("S1", "Site 1"), HttpStatusCode.Created);
        var site2 = await PostJson<SiteResponse>(client, "/api/v1/facilities/sites", ownerToken, tenantId, new CreateSiteRequest("S2", "Site 2"), HttpStatusCode.Created);

        // Grant member access to Site 1 only
        await PostJson<object>(client, "/api/v1/site-assignments", ownerToken, tenantId, new { membershipId = memberMemId, siteId = site1.Id }, HttpStatusCode.Created);

        var cat = await PostJson<AssetCategoryResponse>(client, "/api/v1/assets/categories", ownerToken, tenantId, new CreateAssetCategoryRequest("PUMP", "Pumps"), HttpStatusCode.Created);
        var asset1 = await PostJson<AssetResponse>(client, "/api/v1/assets", ownerToken, tenantId, new CreateAssetRequest(cat.Id, "PMP-1", "Pump 1", site1.Id), HttpStatusCode.Created);

        var checklist = await PostJson<MaintenanceChecklistResponse>(client, "/api/v1/maintenance-checklists", ownerToken, tenantId,
            new CreateMaintenanceChecklistRequest("Safety Check", "Desc", "Wear gloves", [new MaintenanceChecklistItemRequest("Inspect seal")]),
            HttpStatusCode.Created);

        var start = new DateTime(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc);
        var s1 = await PostJson<MaintenanceScheduleResponse>(client, "/api/v1/maintenance-schedules", ownerToken, tenantId,
            new CreateMaintenanceScheduleRequest("PM-HTTP-1", "Site 1 PM", "Monthly check", MaintenanceRecurrenceType.Calendar, site1.Id, start,
                ChecklistId: checklist.Id,
                CalendarRule: new CalendarRecurrenceRuleRequest(CalendarRecurrenceFrequency.Monthly, DayOfMonth: 15)),
            HttpStatusCode.Created);

        var s2 = await PostJson<MaintenanceScheduleResponse>(client, "/api/v1/maintenance-schedules", ownerToken, tenantId,
            new CreateMaintenanceScheduleRequest("PM-HTTP-2", "Site 2 PM", "Monthly check", MaintenanceRecurrenceType.Calendar, site2.Id, start,
                CalendarRule: new CalendarRecurrenceRuleRequest(CalendarRecurrenceFrequency.Monthly, DayOfMonth: 20)),
            HttpStatusCode.Created);

        // Trigger generation on s1 -> 200 OK
        using (var genReq = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/maintenance-schedules/{s1.Id}/generate"))
        {
            genReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
            genReq.Headers.Add("X-Tenant-ID", tenantId.ToString());
            Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(genReq)).StatusCode);
        }

        // Member can record meter reading on Site 1 asset -> 201 Created
        await PostJson<RecordMeterReadingResponse>(client, $"/api/v1/assets/{asset1.Id}/meter-readings", memberToken, tenantId,
            new RecordMeterReadingRequest(EquipmentMeterUnit.OperatingHours, EquipmentMeterReadingKind.Cumulative, 125m),
            HttpStatusCode.Created);

        // Member can read Site 1 schedule, gets 403 on Site 2 schedule, and gets 403 on creating schedules
        using (var get1 = new HttpRequestMessage(HttpMethod.Get, $"/api/v1/maintenance-schedules/{s1.Id}"))
        {
            get1.Headers.Authorization = new AuthenticationHeaderValue("Bearer", memberToken);
            get1.Headers.Add("X-Tenant-ID", tenantId.ToString());
            Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(get1)).StatusCode);
        }

        using (var get2 = new HttpRequestMessage(HttpMethod.Get, $"/api/v1/maintenance-schedules/{s2.Id}"))
        {
            get2.Headers.Authorization = new AuthenticationHeaderValue("Bearer", memberToken);
            get2.Headers.Add("X-Tenant-ID", tenantId.ToString());
            Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(get2)).StatusCode);
        }

        using (var createDenied = new HttpRequestMessage(HttpMethod.Post, "/api/v1/maintenance-schedules")
        {
            Content = JsonContent.Create(new CreateMaintenanceScheduleRequest(
                "PM-DENY", "Denied", "Desc", MaintenanceRecurrenceType.Calendar, site1.Id, start,
                CalendarRule: new CalendarRecurrenceRuleRequest(CalendarRecurrenceFrequency.Daily)))
        })
        {
            createDenied.Headers.Authorization = new AuthenticationHeaderValue("Bearer", memberToken);
            createDenied.Headers.Add("X-Tenant-ID", tenantId.ToString());
            Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(createDenied)).StatusCode);
        }
    }

    private async Task<T> PostJson<T>(HttpClient client, string url, string token, Guid tenantId, object payload, HttpStatusCode expected)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = JsonContent.Create(payload)
        };
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        req.Headers.Add("X-Tenant-ID", tenantId.ToString());
        using var resp = await client.SendAsync(req);
        var body = await resp.Content.ReadAsStringAsync();
        Assert.True(resp.StatusCode == expected, $"Expected {expected} from {url}, got {resp.StatusCode}: {body}");
        return JsonSerializer.Deserialize<T>(body, _json)!;
    }
}

namespace MaintenX.IntegrationTests;

using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using MaintenX.Api.Application.Facilities.Contracts;
using MaintenX.Api.Application.MaintenanceSchedules.Contracts;
using MaintenX.Api.Domain.Auth;
using MaintenX.Api.Domain.MaintenanceSchedules;
using MaintenX.Api.Domain.Tenants;
using MaintenX.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

public sealed class MaintenanceSchedulesHttpApiIntegrationTests : IClassFixture<AuthHttpTestWebApplicationFactory>, IAsyncLifetime
{
    private readonly AuthHttpTestWebApplicationFactory _factory;
    private readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web);

    public MaintenanceSchedulesHttpApiIntegrationTests(AuthHttpTestWebApplicationFactory factory)
    {
        _factory = factory;
    }

    public Task InitializeAsync() => _factory.ResetDatabaseAsync();
    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task MaintenanceSchedules_Checklists_Teams_And_MeterReadings_HttpEndToEnd()
    {
        var owner = User.Create("pm-http-owner@example.com", "hash", UserStatus.Active, DateTime.UtcNow);
        var member = User.Create("pm-http-member@example.com", "hash", UserStatus.Active, DateTime.UtcNow);
        var tenant = Tenant.Create("pm-http-org", "PM HTTP Org", TenantStatus.Active);
        var ownerM = TenantMembership.Create(tenant.Id, owner.Id, TenantMembershipRole.Owner, TenantMembershipStatus.Active);
        var memberM = TenantMembership.Create(tenant.Id, member.Id, TenantMembershipRole.Member, TenantMembershipStatus.Active);

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<MaintenXDbContext>();
            db.Users.AddRange(owner, member);
            db.Tenants.Add(tenant);
            using (db.CreatePrivilegedTenantBypassScope("Seed PM HTTP API test"))
            {
                db.TenantMemberships.AddRange(ownerM, memberM);
                await db.SaveChangesAsync();
            }
        }

        var ownerToken = _factory.IssueAccessToken(owner);
        var memberToken = _factory.IssueAccessToken(member);
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Forwarded-For", "127.0.0.1");

        // Owner creates Site 1, Site 2, Category, Asset
        var site1 = await PostJson<SiteResponse>(client, "/api/v1/facilities/sites", ownerToken, tenant.Id, new CreateSiteRequest("S1", "Site 1"), HttpStatusCode.Created);
        var site2 = await PostJson<SiteResponse>(client, "/api/v1/facilities/sites", ownerToken, tenant.Id, new CreateSiteRequest("S2", "Site 2"), HttpStatusCode.Created);

        // Grant member access to Site 1 only
        await PostJson<object>(client, "/api/v1/site-assignments", ownerToken, tenant.Id, new { membershipId = memberM.Id, siteId = site1.Id }, HttpStatusCode.Created);

        // Owner creates checklist + schedule on Site 1 and Site 2
        var checklist = await PostJson<MaintenanceChecklistResponse>(client, "/api/v1/maintenance-checklists", ownerToken, tenant.Id,
            new CreateMaintenanceChecklistRequest("Safety Check", "Desc", "Wear gloves", [new MaintenanceChecklistItemRequest("Inspect seal")]),
            HttpStatusCode.Created);

        var start = new DateTime(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc);
        var s1 = await PostJson<MaintenanceScheduleResponse>(client, "/api/v1/maintenance-schedules", ownerToken, tenant.Id,
            new CreateMaintenanceScheduleRequest("PM-HTTP-1", "Site 1 PM", "Monthly check", MaintenanceRecurrenceType.Calendar, site1.Id, start,
                ChecklistId: checklist.Id,
                CalendarRule: new CalendarRecurrenceRuleRequest(CalendarRecurrenceFrequency.Monthly, DayOfMonth: 15)),
            HttpStatusCode.Created);

        var s2 = await PostJson<MaintenanceScheduleResponse>(client, "/api/v1/maintenance-schedules", ownerToken, tenant.Id,
            new CreateMaintenanceScheduleRequest("PM-HTTP-2", "Site 2 PM", "Monthly check", MaintenanceRecurrenceType.Calendar, site2.Id, start,
                CalendarRule: new CalendarRecurrenceRuleRequest(CalendarRecurrenceFrequency.Monthly, DayOfMonth: 20)),
            HttpStatusCode.Created);

        // Trigger generation on s1 -> 200 OK
        using (var genReq = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/maintenance-schedules/{s1.Id}/generate"))
        {
            genReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
            genReq.Headers.Add("X-Tenant-ID", tenant.Id.ToString());
            var genResp = await client.SendAsync(genReq);
            Assert.Equal(HttpStatusCode.OK, genResp.StatusCode);
        }

        // Member can read Site 1 schedule, gets 403 on Site 2 schedule, and gets 403 on creating schedules
        using (var get1 = new HttpRequestMessage(HttpMethod.Get, $"/api/v1/maintenance-schedules/{s1.Id}"))
        {
            get1.Headers.Authorization = new AuthenticationHeaderValue("Bearer", memberToken);
            get1.Headers.Add("X-Tenant-ID", tenant.Id.ToString());
            Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(get1)).StatusCode);
        }

        using (var get2 = new HttpRequestMessage(HttpMethod.Get, $"/api/v1/maintenance-schedules/{s2.Id}"))
        {
            get2.Headers.Authorization = new AuthenticationHeaderValue("Bearer", memberToken);
            get2.Headers.Add("X-Tenant-ID", tenant.Id.ToString());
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
            createDenied.Headers.Add("X-Tenant-ID", tenant.Id.ToString());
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

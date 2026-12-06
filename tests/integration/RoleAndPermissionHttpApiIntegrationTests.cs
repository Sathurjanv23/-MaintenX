namespace MaintenX.IntegrationTests;

using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using MaintenX.Api.Application.Auth.Contracts;
using MaintenX.Api.Domain.Tenants;
using MaintenX.Api.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Xunit;

/// <summary>
/// FEAT-004 Task 4.8.3 — Role &amp; Permission HTTP API Integration Tests.
/// Validates /api/v1/tenants/memberships/{id}/role, /api/v1/tenants/ownership/transfer,
/// /api/v1/tenants/audit, and /api/v1/tenants/permissions/me over HTTP with real JWTs.
/// </summary>
public class RoleAndPermissionHttpApiIntegrationTests : IAsyncLifetime
{
    private readonly IConfiguration _configuration;
    private readonly string _adminConnectionString;
    private readonly string _testConnectionString;
    private string _databaseName = string.Empty;
    private string _isolatedConnectionString = string.Empty;
    private WebApplicationFactory<Program> _factory = null!;

    public RoleAndPermissionHttpApiIntegrationTests()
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
            async (conn) =>
            {
                var options = new DbContextOptionsBuilder<MaintenXDbContext>()
                    .UseNpgsql(conn)
                    .Options;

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
    }

    public async Task DisposeAsync()
    {
        _factory.Dispose();
        if (!string.IsNullOrWhiteSpace(_databaseName))
        {
            await TestDatabaseGuard.DropDatabaseSafelyAsync(_databaseName, _adminConnectionString);
        }
    }

    private MaintenXDbContext CreateDbContext()
    {
        var options = new DbContextOptionsBuilder<MaintenXDbContext>()
            .UseNpgsql(_isolatedConnectionString)
            .Options;

        return new MaintenXDbContext(options);
    }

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
    public async Task RoleAssignment_OwnershipTransfer_Audit_AndEffectivePermissions_OverHttp()
    {
        var (ownerToken, ownerId) = await RegisterAndLoginAsync($"rp.own.{Guid.NewGuid():N}@maintenx.internal");
        var (memberToken, memberId) = await RegisterAndLoginAsync($"rp.mem.{Guid.NewGuid():N}@maintenx.internal");

        Guid tenantId;
        Guid memberMemId;
        using (var db = CreateDbContext())
        {
            var tenant = Tenant.Create("rp-http-org", "RP HTTP Org", TenantStatus.Active);
            db.Tenants.Add(tenant);
            await db.SaveChangesAsync();
            tenantId = tenant.Id;

            var ownMem = TenantMembership.Create(tenantId, ownerId, TenantMembershipRole.Owner, TenantMembershipStatus.Active);
            var memMem = TenantMembership.Create(tenantId, memberId, TenantMembershipRole.Member, TenantMembershipStatus.Active);
            memberMemId = memMem.Id;

            using (db.CreatePrivilegedTenantBypassScope("seed"))
            {
                db.TenantMemberships.AddRange(ownMem, memMem);
                await db.SaveChangesAsync();
            }
        }

        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Forwarded-For", "127.0.0.1");

        // 1. Member queries effective permissions (200, tenant.metadata.read and tenant.facilities.read)
        using (var permReq = new HttpRequestMessage(HttpMethod.Get, "/api/v1/tenants/permissions/me"))
        {
            permReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", memberToken);
            permReq.Headers.Add("X-Tenant-ID", tenantId.ToString());
            using var permResp = await client.SendAsync(permReq);
            Assert.Equal(HttpStatusCode.OK, permResp.StatusCode);
            using var doc = JsonDocument.Parse(await permResp.Content.ReadAsStringAsync());
            Assert.Equal("Member", doc.RootElement.GetProperty("role").GetString());
            Assert.Equal(2, doc.RootElement.GetProperty("permissions").GetArrayLength());
        }

        // 2. Member denied audit log (403)
        using (var audReq = new HttpRequestMessage(HttpMethod.Get, "/api/v1/tenants/audit"))
        {
            audReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", memberToken);
            audReq.Headers.Add("X-Tenant-ID", tenantId.ToString());
            Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(audReq)).StatusCode);
        }

        // 3. Owner promotes Member -> Administrator
        using (var roleReq = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/tenants/memberships/{memberMemId}/role")
        {
            Content = JsonContent.Create(new { role = TenantMembershipRole.Administrator, reason = "Promote via HTTP" })
        })
        {
            roleReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
            roleReq.Headers.Add("X-Tenant-ID", tenantId.ToString());
            Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(roleReq)).StatusCode);
        }

        // 4. Owner transfers ownership to new Administrator
        using (var ownReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/tenants/ownership/transfer")
        {
            Content = JsonContent.Create(new { targetMembershipId = memberMemId, reason = "Transfer via HTTP" })
        })
        {
            ownReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
            ownReq.Headers.Add("X-Tenant-ID", tenantId.ToString());
            Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(ownReq)).StatusCode);
        }

        // 5. New Owner queries tenant audit (200)
        using (var ownAudReq = new HttpRequestMessage(HttpMethod.Get, "/api/v1/tenants/audit"))
        {
            ownAudReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", memberToken);
            ownAudReq.Headers.Add("X-Tenant-ID", tenantId.ToString());
            Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(ownAudReq)).StatusCode);
        }
    }
}

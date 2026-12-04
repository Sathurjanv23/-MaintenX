namespace MaintenX.IntegrationTests;

using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using MaintenX.Api.Application.Auth.Contracts;
using MaintenX.Api.Domain.Auth;
using MaintenX.Api.Domain.Authorization;
using MaintenX.Api.Domain.Tenants;
using MaintenX.Api.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Xunit;

/// <summary>
/// FEAT-004 Task 4.8.1 — Platform Administration HTTP API Integration Tests.
/// Validates /api/v1/platform/* endpoints with real JWT Bearer tokens and PostgreSQL 16.
/// </summary>
public class PlatformAdminHttpApiIntegrationTests : IAsyncLifetime
{
    private readonly IConfiguration _configuration;
    private readonly string _adminConnectionString;
    private readonly string _testConnectionString;
    private string _databaseName = string.Empty;
    private string _isolatedConnectionString = string.Empty;
    private WebApplicationFactory<Program> _factory = null!;

    public PlatformAdminHttpApiIntegrationTests()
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
    public async Task PlatformAdminEndpoints_EnforceAuthorizationAndExecuteLifecycleOperations()
    {
        var (adminToken, adminUserId) = await RegisterAndLoginAsync($"platapi.adm.{Guid.NewGuid():N}@maintenx.internal");
        var (userToken, _) = await RegisterAndLoginAsync($"platapi.usr.{Guid.NewGuid():N}@maintenx.internal");

        Guid tenantId;
        using (var db = CreateDbContext())
        {
            var tenant = Tenant.Create("plat-http-org", "Plat HTTP Org", TenantStatus.PendingOnboarding);
            db.Tenants.Add(tenant);
            db.PlatformRoleGrants.Add(PlatformRoleGrant.CreateForBootstrap(adminUserId, PlatformRole.PlatformAdministrator, "os:deploy@host", DateTime.UtcNow));
            await db.SaveChangesAsync();
            tenantId = tenant.Id;
        }

        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Forwarded-For", "127.0.0.1");

        // 1. Standard user denied (403)
        using (var usrReq = new HttpRequestMessage(HttpMethod.Get, "/api/v1/platform/tenants"))
        {
            usrReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", userToken);
            using var usrResp = await client.SendAsync(usrReq);
            Assert.Equal(HttpStatusCode.Forbidden, usrResp.StatusCode);
        }

        // 2. Platform admin lists tenants (200)
        using (var listReq = new HttpRequestMessage(HttpMethod.Get, "/api/v1/platform/tenants?status=PendingOnboarding"))
        {
            listReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
            using var listResp = await client.SendAsync(listReq);
            Assert.Equal(HttpStatusCode.OK, listResp.StatusCode);
        }

        // 3. Platform admin activates tenant (200)
        using (var actReq = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/platform/tenants/{tenantId}/activate")
        {
            Content = JsonContent.Create(new { reason = "Approved via HTTP API", expectedVersion = 1 })
        })
        {
            actReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
            using var actResp = await client.SendAsync(actReq);
            Assert.Equal(HttpStatusCode.OK, actResp.StatusCode);
        }

        // 4. Platform admin suspends tenant (200)
        using (var suspReq = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/platform/tenants/{tenantId}/suspend")
        {
            Content = JsonContent.Create(new { reason = "Suspended via HTTP API", expectedVersion = 2 })
        })
        {
            suspReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
            using var suspResp = await client.SendAsync(suspReq);
            Assert.Equal(HttpStatusCode.OK, suspResp.StatusCode);
        }
    }
}

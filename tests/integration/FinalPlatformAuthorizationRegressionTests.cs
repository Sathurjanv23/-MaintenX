namespace MaintenX.IntegrationTests;

using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using MaintenX.Api.Application.Auth.Contracts;
using MaintenX.Api.Domain.Auth;
using MaintenX.Api.Domain.Authorization;
using MaintenX.Api.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Xunit;

/// <summary>
/// FEAT-004 Task 4.9.1 — Final Platform Authorization Security Regression Suite.
/// Validates end-to-end HTTP platform grant revocation via /api/v1/platform/grants/{grantId}/revoke,
/// immediate denial of subsequent requests using the revoked admin's JWT, and durable PlatformAdministratorRevoked audit.
/// </summary>
public class FinalPlatformAuthorizationRegressionTests : IAsyncLifetime
{
    private readonly IConfiguration _configuration;
    private readonly string _adminConnectionString;
    private readonly string _testConnectionString;
    private string _databaseName = string.Empty;
    private string _isolatedConnectionString = string.Empty;
    private WebApplicationFactory<Program> _factory = null!;

    public FinalPlatformAuthorizationRegressionTests()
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

        await client.PostAsJsonAsync("/api/v1/auth/register", new RegisterRequest(email, "ValidPassword123!"));
        var loginResp = await client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(email, "ValidPassword123!"));
        var login = await loginResp.Content.ReadFromJsonAsync<LoginResponse>();

        using var db = CreateDbContext();
        var user = await db.Users.SingleAsync(u => u.Email == email);
        return (login!.AccessToken, user.Id);
    }

    [Fact]
    public async Task HttpRevocation_ImmediatelyInvalidatesBearerAccess_AndRecordsPlatformAdministratorRevoked()
    {
        var (adm1Token, adm1Id) = await RegisterAndLoginAsync($"fp.adm1.{Guid.NewGuid():N}@maintenx.internal");
        var (adm2Token, adm2Id) = await RegisterAndLoginAsync($"fp.adm2.{Guid.NewGuid():N}@maintenx.internal");

        Guid grant2Id;
        using (var db = CreateDbContext())
        {
            var g1 = PlatformRoleGrant.CreateForBootstrap(adm1Id, PlatformRole.PlatformAdministrator, "os:deploy@host", DateTime.UtcNow);
            var g2 = PlatformRoleGrant.Create(adm2Id, PlatformRole.PlatformAdministrator, adm1Id, DateTime.UtcNow);
            db.PlatformRoleGrants.AddRange(g1, g2);
            await db.SaveChangesAsync();
            grant2Id = g2.Id;
        }

        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Forwarded-For", "127.0.0.1");

        // 1. Admin2 can list platform tenants before revocation
        using (var preReq = new HttpRequestMessage(HttpMethod.Get, "/api/v1/platform/tenants"))
        {
            preReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", adm2Token);
            Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(preReq)).StatusCode);
        }

        // 2. Admin1 revokes Admin2 over HTTP
        using (var revReq = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/platform/grants/{grant2Id}/revoke")
        {
            Content = JsonContent.Create(new { reason = "Final regression revocation", expectedVersion = 1 })
        })
        {
            revReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", adm1Token);
            Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(revReq)).StatusCode);
        }

        // 3. Admin2 immediately receives 403 Forbidden using same JWT
        using (var postReq = new HttpRequestMessage(HttpMethod.Get, "/api/v1/platform/tenants"))
        {
            postReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", adm2Token);
            Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(postReq)).StatusCode);
        }

        // 4. Verify PlatformAdministratorRevoked audit event
        using var verifyDb = CreateDbContext();
        var audit = await verifyDb.SecurityAuditEvents.SingleAsync(a => a.UserId == adm2Id && a.EventType == SecurityAuditEventType.PlatformAdministratorRevoked);
        Assert.Equal($"grant_{grant2Id:N}", audit.DetectedLineage);
    }
}

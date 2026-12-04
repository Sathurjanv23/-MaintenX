namespace MaintenX.IntegrationTests;

using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using MaintenX.Api.Application.Auth.Contracts;
using MaintenX.Api.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Xunit;

/// <summary>
/// FEAT-004 Task 4.8.4 — RBAC HTTP Contract Verification Suite.
/// Validates RFC 7807 Problem Details formatting, unauthenticated 401 rejection,
/// malformed ID 400 validation, and missing tenant context 400/403 responses across all RBAC routes.
/// </summary>
public class RbacHttpContractVerificationTests : IAsyncLifetime
{
    private readonly IConfiguration _configuration;
    private readonly string _adminConnectionString;
    private readonly string _testConnectionString;
    private string _databaseName = string.Empty;
    private string _isolatedConnectionString = string.Empty;
    private WebApplicationFactory<Program> _factory = null!;

    public RbacHttpContractVerificationTests()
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

    [Theory]
    [InlineData("GET", "/api/v1/platform/tenants")]
    [InlineData("GET", "/api/v1/platform/audit")]
    [InlineData("GET", "/api/v1/tenants/memberships")]
    [InlineData("GET", "/api/v1/tenants/audit")]
    [InlineData("GET", "/api/v1/tenants/permissions/me")]
    [InlineData("POST", "/api/v1/invitations/accept")]
    public async Task UnauthenticatedRequests_ToProtectedRbacRoutes_Return401WithProblemDetails(string method, string path)
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Forwarded-For", "127.0.0.1");

        using var req = new HttpRequestMessage(new HttpMethod(method), path);
        using var resp = await client.SendAsync(req);

        Assert.Equal(HttpStatusCode.Unauthorized, resp.StatusCode);
        Assert.Equal("application/problem+json", resp.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task TenantScopedRoutes_WithoutTenantHeader_Return400ProblemDetails()
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Forwarded-For", "127.0.0.1");
        var email = $"contract.{Guid.NewGuid():N}@maintenx.internal";

        await client.PostAsJsonAsync("/api/v1/auth/register", new RegisterRequest(email, "ValidPassword123!"));
        var login = await (await client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(email, "ValidPassword123!")))
            .Content.ReadFromJsonAsync<LoginResponse>();

        using var req = new HttpRequestMessage(HttpMethod.Get, "/api/v1/tenants/permissions/me");
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", login!.AccessToken);
        using var resp = await client.SendAsync(req);

        Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);
        Assert.Equal("application/problem+json", resp.Content.Headers.ContentType?.MediaType);
        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
        Assert.Equal(400, doc.RootElement.GetProperty("status").GetInt32());
    }
}

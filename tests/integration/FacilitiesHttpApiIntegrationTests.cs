namespace MaintenX.IntegrationTests;

using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using MaintenX.Api.Application.Auth.Contracts;
using MaintenX.Api.Application.Facilities.Contracts;
using MaintenX.Api.Domain.Tenants;
using MaintenX.Api.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Xunit;

public sealed class FacilitiesHttpApiIntegrationTests : IAsyncLifetime
{
    private readonly IConfiguration _configuration;
    private readonly string _adminConnectionString;
    private readonly string _testConnectionString;
    private string _databaseName = string.Empty;
    private string _isolatedConnectionString = string.Empty;
    private WebApplicationFactory<Program> _factory = null!;
    private HttpClient _client = null!;

    public FacilitiesHttpApiIntegrationTests()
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
        _client = _factory.CreateClient();
        _client.DefaultRequestHeaders.Add("X-Forwarded-For", "127.0.0.1");
    }

    public async Task DisposeAsync()
    {
        _client.Dispose();
        await _factory.DisposeAsync();
        if (!string.IsNullOrWhiteSpace(_databaseName))
        {
            await TestDatabaseGuard.DropDatabaseSafelyAsync(_databaseName, _adminConnectionString);
        }
    }

    private MaintenXDbContext CreateDbContext() =>
        new(new DbContextOptionsBuilder<MaintenXDbContext>()
            .UseNpgsql(_isolatedConnectionString)
            .Options);

    private async Task<(string Token, Guid UserId)> RegisterAndLoginAsync(string email)
    {
        await _client.PostAsJsonAsync("/api/v1/auth/register", new RegisterRequest(email, "SuperSecretPassword123!"));
        var loginRes = await _client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(email, "SuperSecretPassword123!"));
        loginRes.EnsureSuccessStatusCode();
        var body = await loginRes.Content.ReadFromJsonAsync<LoginResponse>();
        using var db = CreateDbContext();
        var user = await db.Users.SingleAsync(u => u.Email == email);
        return (body!.AccessToken, user.Id);
    }

    [Fact]
    public async Task FacilitiesHttpEndpoints_EnforceAuthRbacHierarchyAndTenantIsolation()
    {
        // Unauthenticated must return 401
        var unauthRes = await _client.GetAsync("/api/v1/sites");
        Assert.Equal(HttpStatusCode.Unauthorized, unauthRes.StatusCode);

        var (ownerToken, ownerId) = await RegisterAndLoginAsync($"f.own.{Guid.NewGuid():N}@maintenx.internal");
        var (memberToken, memberId) = await RegisterAndLoginAsync($"f.mem.{Guid.NewGuid():N}@maintenx.internal");
        var (otherToken, otherId) = await RegisterAndLoginAsync($"f.oth.{Guid.NewGuid():N}@maintenx.internal");

        Guid tenantAId, tenantBId;
        using (var db = CreateDbContext())
        {
            var tenantA = Tenant.Create("fac-http-a", "HTTP Fac A", TenantStatus.Active);
            var tenantB = Tenant.Create("fac-http-b", "HTTP Fac B", TenantStatus.Active);
            db.Tenants.AddRange(tenantA, tenantB);
            await db.SaveChangesAsync();
            tenantAId = tenantA.Id;
            tenantBId = tenantB.Id;

            using (db.CreatePrivilegedTenantBypassScope("seed"))
            {
                db.TenantMemberships.AddRange(
                    TenantMembership.Create(tenantAId, ownerId, TenantMembershipRole.Owner, TenantMembershipStatus.Active),
                    TenantMembership.Create(tenantAId, memberId, TenantMembershipRole.Member, TenantMembershipStatus.Active),
                    TenantMembership.Create(tenantBId, otherId, TenantMembershipRole.Owner, TenantMembershipStatus.Active));
                await db.SaveChangesAsync();
            }
        }

        // Owner creates Site -> Building -> Floor (-1) -> Unit
        using var createSiteReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/sites")
        {
            Headers = { Authorization = new AuthenticationHeaderValue("Bearer", ownerToken) },
            Content = JsonContent.Create(new CreateSiteRequest("hq-1", "Main Campus"))
        };
        createSiteReq.Headers.Add("X-Tenant-Id", tenantAId.ToString());
        var siteRes = await _client.SendAsync(createSiteReq);
        Assert.Equal(HttpStatusCode.Created, siteRes.StatusCode);
        var site = await siteRes.Content.ReadFromJsonAsync<SiteResponse>();

        // Member can read sites (200) but cannot create sites (403)
        using var memReadReq = new HttpRequestMessage(HttpMethod.Get, "/api/v1/sites")
        {
            Headers = { Authorization = new AuthenticationHeaderValue("Bearer", memberToken) }
        };
        memReadReq.Headers.Add("X-Tenant-Id", tenantAId.ToString());
        Assert.Equal(HttpStatusCode.OK, (await _client.SendAsync(memReadReq)).StatusCode);

        using var memCreateReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/sites")
        {
            Headers = { Authorization = new AuthenticationHeaderValue("Bearer", memberToken) },
            Content = JsonContent.Create(new CreateSiteRequest("hq-2", "Denied"))
        };
        memCreateReq.Headers.Add("X-Tenant-Id", tenantAId.ToString());
        Assert.Equal(HttpStatusCode.Forbidden, (await _client.SendAsync(memCreateReq)).StatusCode);

        // Cross-tenant lookup from Tenant B returns 404
        using var crossReq = new HttpRequestMessage(HttpMethod.Get, $"/api/v1/sites/{site!.Id}")
        {
            Headers = { Authorization = new AuthenticationHeaderValue("Bearer", otherToken) }
        };
        crossReq.Headers.Add("X-Tenant-Id", tenantBId.ToString());
        Assert.Equal(HttpStatusCode.NotFound, (await _client.SendAsync(crossReq)).StatusCode);
    }
}

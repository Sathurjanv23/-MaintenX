namespace MaintenX.IntegrationTests;

using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using MaintenX.Api.Application.Auth.Contracts;
using MaintenX.Api.Application.Tenancy.Contracts;
using MaintenX.Api.Domain.Auth;
using MaintenX.Api.Domain.Tenants;
using MaintenX.Api.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Xunit;

/// <summary>
/// FEAT-004 Task 4.8.2 — Membership Management HTTP API Integration Tests.
/// Validates end-to-end HTTP invitation creation, acceptance, membership listing, suspension, restoration, and revocation.
/// </summary>
public class MembershipManagementHttpApiIntegrationTests : IAsyncLifetime
{
    private readonly IConfiguration _configuration;
    private readonly string _adminConnectionString;
    private readonly string _testConnectionString;
    private string _databaseName = string.Empty;
    private string _isolatedConnectionString = string.Empty;
    private WebApplicationFactory<Program> _factory = null!;

    public MembershipManagementHttpApiIntegrationTests()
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
    public async Task EndToEnd_InviteAcceptSuspendRestoreRevoke_OverHttp()
    {
        var (ownerToken, ownerId) = await RegisterAndLoginAsync($"http.own.{Guid.NewGuid():N}@maintenx.internal");
        var inviteeEmail = $"http.inv.{Guid.NewGuid():N}@maintenx.internal";
        var (inviteeToken, inviteeId) = await RegisterAndLoginAsync(inviteeEmail);

        Guid tenantId;
        using (var db = CreateDbContext())
        {
            var now = DateTime.UtcNow;
            var verification = EmailVerificationToken.Create(inviteeId, inviteeEmail, System.Security.Cryptography.SHA256.HashData(Guid.NewGuid().ToByteArray()), now);
            verification.MarkVerified(now);
            db.EmailVerificationTokens.Add(verification);
            var tenant = Tenant.Create("http-mem-org", "HTTP Mem Org", TenantStatus.Active);
            db.Tenants.Add(tenant);
            await db.SaveChangesAsync();
            tenantId = tenant.Id;

            using (db.CreatePrivilegedTenantBypassScope("seed"))
            {
                db.TenantMemberships.Add(TenantMembership.Create(tenantId, ownerId, TenantMembershipRole.Owner, TenantMembershipStatus.Active));
                await db.SaveChangesAsync();
            }
        }

        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Forwarded-For", "127.0.0.1");

        // 1. Owner creates invitation over HTTP
        string rawToken;
        using (var invReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/tenants/invitations")
        {
            Content = JsonContent.Create(new CreateTenantInvitationRequest(inviteeEmail, TenantMembershipRole.Member))
        })
        {
            invReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
            invReq.Headers.Add("X-Tenant-ID", tenantId.ToString());
            using var invResp = await client.SendAsync(invReq);
            Assert.Equal(HttpStatusCode.Created, invResp.StatusCode);
            using var doc = JsonDocument.Parse(await invResp.Content.ReadAsStringAsync());
            rawToken = doc.RootElement.GetProperty("rawToken").GetString()!;
        }

        // 2. Invitee accepts invitation (tenant-neutral)
        Guid newMembershipId;
        using (var accReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/invitations/accept")
        {
            Content = JsonContent.Create(new AcceptTenantInvitationRequest(rawToken))
        })
        {
            accReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", inviteeToken);
            using var accResp = await client.SendAsync(accReq);
            Assert.Equal(HttpStatusCode.OK, accResp.StatusCode);
            var mem = await accResp.Content.ReadFromJsonAsync<TenantMembershipResponse>();
            newMembershipId = mem!.MembershipId;
        }

        // 3. Owner lists memberships
        using (var listReq = new HttpRequestMessage(HttpMethod.Get, "/api/v1/tenants/memberships"))
        {
            listReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
            listReq.Headers.Add("X-Tenant-ID", tenantId.ToString());
            using var listResp = await client.SendAsync(listReq);
            Assert.Equal(HttpStatusCode.OK, listResp.StatusCode);
        }

        // 4. Member cannot list memberships (403)
        using (var memListReq = new HttpRequestMessage(HttpMethod.Get, "/api/v1/tenants/memberships"))
        {
            memListReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", inviteeToken);
            memListReq.Headers.Add("X-Tenant-ID", tenantId.ToString());
            using var memListResp = await client.SendAsync(memListReq);
            Assert.Equal(HttpStatusCode.Forbidden, memListResp.StatusCode);
        }

        // 5. Owner suspends, restores, and revokes new member
        using (var suspReq = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/tenants/memberships/{newMembershipId}/suspend")
        {
            Content = JsonContent.Create(new { reason = "HTTP suspend test" })
        })
        {
            suspReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
            suspReq.Headers.Add("X-Tenant-ID", tenantId.ToString());
            Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(suspReq)).StatusCode);
        }

        using (var restReq = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/tenants/memberships/{newMembershipId}/restore")
        {
            Content = JsonContent.Create(new { reason = "HTTP restore test" })
        })
        {
            restReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
            restReq.Headers.Add("X-Tenant-ID", tenantId.ToString());
            Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(restReq)).StatusCode);
        }

        using (var revReq = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/tenants/memberships/{newMembershipId}/revoke")
        {
            Content = JsonContent.Create(new { reason = "HTTP revoke test" })
        })
        {
            revReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
            revReq.Headers.Add("X-Tenant-ID", tenantId.ToString());
            Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(revReq)).StatusCode);
        }
    }
}

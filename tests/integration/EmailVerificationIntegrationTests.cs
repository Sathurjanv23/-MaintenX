namespace MaintenX.IntegrationTests;

using MaintenX.Api.Application.Auth.Contracts;
using MaintenX.Api.Application.Auth.Services;
using MaintenX.Api.Domain.Auth;
using MaintenX.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Xunit;

public sealed class EmailVerificationIntegrationTests : IAsyncLifetime
{
    private readonly IConfiguration _configuration;
    private readonly string _adminConnectionString;
    private readonly string _testConnectionString;
    private string _isolatedConnectionString = string.Empty;
    private string _isolatedDbName = string.Empty;

    public EmailVerificationIntegrationTests()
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
        var (dbName, isolatedConn) = await TestDatabaseGuard.ProvisionAndInitializeAsync(
            _adminConnectionString,
            _testConnectionString,
            _configuration,
            async connStr =>
            {
                var options = new DbContextOptionsBuilder<MaintenXDbContext>()
                    .UseNpgsql(connStr)
                    .Options;
                using var ctx = new MaintenXDbContext(options);
                await ctx.Database.MigrateAsync();
            });

        _isolatedDbName = dbName;
        _isolatedConnectionString = isolatedConn;
    }

    public async Task DisposeAsync()
    {
        if (!string.IsNullOrEmpty(_isolatedDbName))
        {
            await TestDatabaseGuard.DropDatabaseSafelyAsync(_isolatedDbName, _adminConnectionString);
        }
    }

    private MaintenXDbContext CreateDbContext() =>
        new(new DbContextOptionsBuilder<MaintenXDbContext>()
            .UseNpgsql(_isolatedConnectionString)
            .Options);

    [Fact]
    public async Task RequestAndConfirmVerification_MarksUserEmailVerified_AndRejectsReplay()
    {
        var now = DateTime.UtcNow;
        var user = User.Create($"ev.{Guid.NewGuid():N}@maintenx.internal", "hash", UserStatus.Active, now);

        using (var seedDb = CreateDbContext())
        {
            seedDb.Users.Add(user);
            await seedDb.SaveChangesAsync();
        }

        var delivery = new CapturingEmailDeliveryService();

        using (var reqDb = CreateDbContext())
        {
            var svc = new EmailVerificationService(reqDb, delivery, TimeProvider.System);
            var reqRes = await svc.RequestVerificationAsync(user.Id, "127.0.0.1");
            Assert.True(reqRes.IsSuccess);
            Assert.NotNull(delivery.LastToken);
        }

        using (var confirmDb = CreateDbContext())
        {
            var svc = new EmailVerificationService(confirmDb, delivery, TimeProvider.System);
            var confirmRes = await svc.ConfirmVerificationAsync(new ConfirmEmailVerificationRequest(delivery.LastToken!), "127.0.0.1");
            Assert.True(confirmRes.IsSuccess);
            Assert.NotNull(confirmRes.VerifiedAtUtc);

            // Replay must be rejected
            var replayRes = await svc.ConfirmVerificationAsync(new ConfirmEmailVerificationRequest(delivery.LastToken!), "127.0.0.1");
            Assert.False(replayRes.IsSuccess);
            Assert.Equal("TOKEN_ALREADY_USED", replayRes.ErrorCode);
        }

        using var verifyDb = CreateDbContext();
        var verifiedTokenExists = await verifyDb.EmailVerificationTokens
            .AsNoTracking()
            .AnyAsync(t => t.UserId == user.Id && t.Email == user.Email && t.VerifiedAtUtc != null);
        Assert.True(verifiedTokenExists);

        var auditTypes = await verifyDb.SecurityAuditEvents
            .AsNoTracking()
            .Where(e => e.UserId == user.Id)
            .Select(e => e.EventType)
            .ToListAsync();
        Assert.Contains(SecurityAuditEventType.EmailVerificationRequested, auditTypes);
        Assert.Contains(SecurityAuditEventType.EmailVerified, auditTypes);
    }

    [Fact]
    public async Task RequestVerification_WhenDeliveryUnconfigured_FailsClosedAndRollsBackToken()
    {
        var now = DateTime.UtcNow;
        var user = User.Create($"fc.{Guid.NewGuid():N}@maintenx.internal", "hash", UserStatus.Active, now);

        using (var seedDb = CreateDbContext())
        {
            seedDb.Users.Add(user);
            await seedDb.SaveChangesAsync();
        }

        using (var reqDb = CreateDbContext())
        {
            var svc = new EmailVerificationService(reqDb, new FailClosedEmailDeliveryService(), TimeProvider.System);
            await Assert.ThrowsAsync<EmailDeliveryUnavailableException>(() => svc.RequestVerificationAsync(user.Id, "127.0.0.1"));
        }

        using var verifyDb = CreateDbContext();
        Assert.False(await verifyDb.EmailVerificationTokens.AsNoTracking().AnyAsync(t => t.UserId == user.Id));
    }

    [Fact]
    public async Task ConfirmVerification_ExpiredOrRevokedOrConcurrent_EnforcesSecurityInvariants()
    {
        var now = DateTime.UtcNow;
        var user = User.Create($"neg.{Guid.NewGuid():N}@maintenx.internal", "hash", UserStatus.Active, now);
        var expiredRaw = "expired-token-secret";
        var expiredHash = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(expiredRaw));
        var expiredToken = EmailVerificationToken.Create(user.Id, user.Email, expiredHash, now.AddHours(-48), TimeSpan.FromHours(24));

        var revokedRaw = "revoked-token-secret";
        var revokedHash = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(revokedRaw));
        var revokedToken = EmailVerificationToken.Create(user.Id, user.Email, revokedHash, now);
        revokedToken.Revoke(now);

        using (var seedDb = CreateDbContext())
        {
            seedDb.Users.Add(user);
            seedDb.EmailVerificationTokens.AddRange(expiredToken, revokedToken);
            await seedDb.SaveChangesAsync();
        }

        var delivery = new CapturingEmailDeliveryService();

        using (var db = CreateDbContext())
        {
            var svc = new EmailVerificationService(db, delivery, TimeProvider.System);
            var expiredRes = await svc.ConfirmVerificationAsync(new ConfirmEmailVerificationRequest(expiredRaw), "127.0.0.1");
            Assert.False(expiredRes.IsSuccess);
            Assert.Equal("TOKEN_EXPIRED", expiredRes.ErrorCode);

            var revokedRes = await svc.ConfirmVerificationAsync(new ConfirmEmailVerificationRequest(revokedRaw), "127.0.0.1");
            Assert.False(revokedRes.IsSuccess);
            Assert.Equal("TOKEN_REVOKED", revokedRes.ErrorCode);

            var reqRes = await svc.RequestVerificationAsync(user.Id, "127.0.0.1");
            Assert.True(reqRes.IsSuccess);
        }

        // Concurrent confirmation of the same token: exactly 1 succeeds, 1 gets TOKEN_ALREADY_USED
        using var db1 = CreateDbContext();
        using var db2 = CreateDbContext();
        var svc1 = new EmailVerificationService(db1, delivery, TimeProvider.System);
        var svc2 = new EmailVerificationService(db2, delivery, TimeProvider.System);

        var results = await Task.WhenAll(
            svc1.ConfirmVerificationAsync(new ConfirmEmailVerificationRequest(delivery.LastToken!), "127.0.0.1"),
            svc2.ConfirmVerificationAsync(new ConfirmEmailVerificationRequest(delivery.LastToken!), "127.0.0.1"));

        Assert.Equal(1, results.Count(r => r.IsSuccess));
        Assert.Equal(1, results.Count(r => !r.IsSuccess && r.ErrorCode == "TOKEN_ALREADY_USED"));
    }

    private sealed class CapturingEmailDeliveryService : IEmailDeliveryService
    {
        public string? LastToken { get; private set; }

        public Task SendEmailVerificationAsync(
            string recipientEmail,
            string verificationToken,
            DateTime expiresAtUtc,
            CancellationToken cancellationToken = default)
        {
            LastToken = verificationToken;
            return Task.CompletedTask;
        }
    }
}

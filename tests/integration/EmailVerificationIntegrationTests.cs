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

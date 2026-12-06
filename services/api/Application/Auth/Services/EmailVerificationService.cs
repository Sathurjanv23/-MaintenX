namespace MaintenX.Api.Application.Auth.Services;

using System.Data;
using System.Security.Cryptography;
using System.Text;
using MaintenX.Api.Application.Auth.Contracts;
using MaintenX.Api.Domain.Auth;
using MaintenX.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

/// <summary>
/// Manages cryptographic email ownership verification tokens with single-use advisory-lock consumption
/// and durable security audit logging.
/// </summary>
public sealed class EmailVerificationService : IEmailVerificationService
{
    private readonly MaintenXDbContext _dbContext;
    private readonly IEmailDeliveryService _emailDelivery;
    private readonly TimeProvider _timeProvider;

    public EmailVerificationService(
        MaintenXDbContext dbContext,
        IEmailDeliveryService emailDelivery,
        TimeProvider timeProvider)
    {
        _dbContext = dbContext ?? throw new ArgumentNullException(nameof(dbContext));
        _emailDelivery = emailDelivery ?? throw new ArgumentNullException(nameof(emailDelivery));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
    }

    public async Task<EmailVerificationRequestResult> RequestVerificationAsync(
        Guid userId,
        string? clientIp,
        CancellationToken cancellationToken = default)
    {
        if (userId == Guid.Empty)
        {
            return EmailVerificationRequestResult.Unauthorized("Valid authenticated user identity is required.");
        }

        var utcNow = _timeProvider.GetUtcNow().UtcDateTime;
        var strategy = _dbContext.Database.CreateExecutionStrategy();

        string? rawTokenToSend = null;
        string? recipientEmail = null;
        DateTime? expiresAtUtc = null;

        var result = await strategy.ExecuteAsync(async () =>
        {
            await using var tx = await _dbContext.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);

            var lockKey = BitConverter.ToInt64(userId.ToByteArray(), 0);
            await _dbContext.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock({lockKey});", cancellationToken);

            var user = await _dbContext.Users.FirstOrDefaultAsync(u => u.Id == userId, cancellationToken);
            if (user is null || user.Status != UserStatus.Active)
            {
                await tx.RollbackAsync(cancellationToken);
                return EmailVerificationRequestResult.Unauthorized("User account is not eligible.");
            }

            var alreadyVerified = await _dbContext.EmailVerificationTokens
                .AsNoTracking()
                .AnyAsync(t => t.UserId == userId
                               && t.Email == user.Email
                               && t.VerifiedAtUtc != null
                               && t.RevokedAtUtc == null,
                    cancellationToken);

            if (alreadyVerified)
            {
                await tx.RollbackAsync(cancellationToken);
                return EmailVerificationRequestResult.AlreadyVerified();
            }

            var activeTokens = await _dbContext.EmailVerificationTokens
                .Where(t => t.UserId == userId && t.VerifiedAtUtc == null && t.RevokedAtUtc == null)
                .ToListAsync(cancellationToken);

            foreach (var existing in activeTokens)
            {
                existing.Revoke(utcNow);
            }

            var rawBytes = RandomNumberGenerator.GetBytes(32);
            var rawToken = Convert.ToBase64String(rawBytes)
                .Replace('+', '-')
                .Replace('/', '_')
                .TrimEnd('=');
            var tokenHash = ComputeTokenHash(rawToken);

            var entity = EmailVerificationToken.Create(user.Id, user.Email, tokenHash, utcNow);
            _dbContext.EmailVerificationTokens.Add(entity);

            _dbContext.SecurityAuditEvents.Add(SecurityAuditEvent.Create(
                SecurityAuditEventType.EmailVerificationRequested,
                utcNow,
                user.Id,
                sessionId: null,
                clientIp,
                SecurityAuditMetadata.Create(
                    SecurityAuditMetadata.Reasons.EmailVerificationRequested,
                    null,
                    SecurityAuditMetadata.Actions.EmailVerificationSent)));

            await _dbContext.SaveChangesAsync(cancellationToken);
            await tx.CommitAsync(cancellationToken);

            rawTokenToSend = rawToken;
            recipientEmail = user.Email;
            expiresAtUtc = entity.ExpiresAtUtc;

            return EmailVerificationRequestResult.Success(entity.ExpiresAtUtc);
        });

        if (rawTokenToSend is not null && recipientEmail is not null && expiresAtUtc.HasValue)
        {
            await _emailDelivery.SendEmailVerificationAsync(recipientEmail, rawTokenToSend, expiresAtUtc.Value, cancellationToken);
        }

        return result;
    }

    public async Task<EmailVerificationConfirmResult> ConfirmVerificationAsync(
        ConfirmEmailVerificationRequest request,
        string? clientIp,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (string.IsNullOrWhiteSpace(request.Token))
        {
            return EmailVerificationConfirmResult.BadRequest("Verification token is required.");
        }

        var tokenHash = ComputeTokenHash(request.Token.Trim());
        var utcNow = _timeProvider.GetUtcNow().UtcDateTime;
        var strategy = _dbContext.Database.CreateExecutionStrategy();

        return await strategy.ExecuteAsync(async () =>
        {
            await using var tx = await _dbContext.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);

            var token = await _dbContext.EmailVerificationTokens
                .FirstOrDefaultAsync(t => t.TokenHash == tokenHash, cancellationToken);

            if (token is null)
            {
                await tx.RollbackAsync(cancellationToken);
                return EmailVerificationConfirmResult.NotFound("Verification token was not found.");
            }

            var lockKey = BitConverter.ToInt64(token.Id.ToByteArray(), 0);
            await _dbContext.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock({lockKey});", cancellationToken);

            await _dbContext.Entry(token).ReloadAsync(cancellationToken);

            if (token.VerifiedAtUtc.HasValue)
            {
                await tx.RollbackAsync(cancellationToken);
                return EmailVerificationConfirmResult.Conflict("Verification token has already been used.", "TOKEN_ALREADY_USED");
            }

            if (token.RevokedAtUtc.HasValue)
            {
                await tx.RollbackAsync(cancellationToken);
                return EmailVerificationConfirmResult.BadRequest("Verification token has been revoked.", "TOKEN_REVOKED");
            }

            if (utcNow >= token.ExpiresAtUtc)
            {
                await tx.RollbackAsync(cancellationToken);
                return EmailVerificationConfirmResult.BadRequest("Verification token has expired.", "TOKEN_EXPIRED");
            }

            var user = await _dbContext.Users.FirstOrDefaultAsync(u => u.Id == token.UserId, cancellationToken);
            if (user is null || user.Status != UserStatus.Active)
            {
                await tx.RollbackAsync(cancellationToken);
                return EmailVerificationConfirmResult.BadRequest("User account is not eligible for email verification.", "USER_NOT_ELIGIBLE");
            }

            if (!string.Equals(user.Email, token.Email, StringComparison.OrdinalIgnoreCase))
            {
                await tx.RollbackAsync(cancellationToken);
                return EmailVerificationConfirmResult.BadRequest("Verification token does not match the current user email.", "EMAIL_MISMATCH");
            }

            token.MarkVerified(utcNow);

            _dbContext.SecurityAuditEvents.Add(SecurityAuditEvent.Create(
                SecurityAuditEventType.EmailVerified,
                utcNow,
                user.Id,
                sessionId: null,
                clientIp,
                SecurityAuditMetadata.Create(
                    SecurityAuditMetadata.Reasons.EmailVerified,
                    null,
                    SecurityAuditMetadata.Actions.EmailVerified)));

            await _dbContext.SaveChangesAsync(cancellationToken);
            await tx.CommitAsync(cancellationToken);

            return EmailVerificationConfirmResult.Success(token.VerifiedAtUtc!.Value);
        });
    }

    private static byte[] ComputeTokenHash(string rawToken) =>
        SHA256.HashData(Encoding.UTF8.GetBytes(rawToken));
}

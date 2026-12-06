namespace MaintenX.Api.Application.Auth.Services;

using Microsoft.Extensions.Logging;

/// <summary>
/// Default safe email delivery adapter that records dispatch metadata without exposing secret tokens in logs.
/// </summary>
public sealed class LoggingEmailDeliveryService : IEmailDeliveryService
{
    private readonly ILogger<LoggingEmailDeliveryService> _logger;

    public LoggingEmailDeliveryService(ILogger<LoggingEmailDeliveryService> logger)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public Task SendEmailVerificationAsync(
        string recipientEmail,
        string verificationToken,
        DateTime expiresAtUtc,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(recipientEmail);
        ArgumentException.ThrowIfNullOrWhiteSpace(verificationToken);

        _logger.LogInformation(
            "Email verification dispatched to {RecipientDomain} expiring at {ExpiresAtUtc:O}.",
            ExtractDomain(recipientEmail),
            expiresAtUtc);

        return Task.CompletedTask;
    }

    private static string ExtractDomain(string email)
    {
        var at = email.IndexOf('@');
        return at >= 0 && at < email.Length - 1 ? email[(at + 1)..] : "unknown";
    }
}

namespace MaintenX.Api.Application.Auth.Services;

using System.Net.Mail;
using MaintenX.Api.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

/// <summary>
/// SMTP-backed transactional email delivery adapter for verified mailbox delivery (e.g., Mailpit/SMTP relay).
/// Never logs raw verification secrets.
/// </summary>
public sealed class SmtpEmailDeliveryService : IEmailDeliveryService
{
    private readonly IOptions<EmailDeliveryOptions> _options;
    private readonly ILogger<SmtpEmailDeliveryService> _logger;

    public SmtpEmailDeliveryService(
        IOptions<EmailDeliveryOptions> options,
        ILogger<SmtpEmailDeliveryService> logger)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public async Task SendEmailVerificationAsync(
        string recipientEmail,
        string verificationToken,
        DateTime expiresAtUtc,
        CancellationToken cancellationToken = default)
    {
        var opts = _options.Value;
        if (!opts.Enabled || string.IsNullOrWhiteSpace(opts.SmtpHost))
        {
            throw new EmailDeliveryUnavailableException("SMTP email delivery is not configured.");
        }

        using var message = new MailMessage
        {
            From = new MailAddress(opts.FromAddress),
            Subject = "MaintenX — Verify your email ownership",
            Body = string.IsNullOrWhiteSpace(opts.VerificationBaseUrl)
                ? $"Your MaintenX email verification token (expires {expiresAtUtc:O}): {verificationToken}"
                : $"Verify your MaintenX email ownership (expires {expiresAtUtc:O}): {opts.VerificationBaseUrl.TrimEnd('/')}/verify-email?token={Uri.EscapeDataString(verificationToken)}",
            IsBodyHtml = false
        };
        message.To.Add(recipientEmail);

        using var client = new SmtpClient(opts.SmtpHost, opts.SmtpPort)
        {
            EnableSsl = opts.UseSsl
        };

        await client.SendMailAsync(message, cancellationToken);

        _logger.LogInformation(
            "SMTP email verification dispatched to domain {RecipientDomain} expiring at {ExpiresAtUtc:O}.",
            recipientEmail.Split('@').LastOrDefault() ?? "unknown",
            expiresAtUtc);
    }
}

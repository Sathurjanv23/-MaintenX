namespace MaintenX.Api.Application.Auth.Services;

/// <summary>
/// Fail-closed email delivery adapter used in deployed environments when no trusted delivery provider is configured.
/// </summary>
public sealed class FailClosedEmailDeliveryService : IEmailDeliveryService
{
    public Task SendEmailVerificationAsync(
        string recipientEmail,
        string verificationToken,
        DateTime expiresAtUtc,
        CancellationToken cancellationToken = default)
    {
        throw new EmailDeliveryUnavailableException(
            "Email ownership verification is unavailable because no trusted email delivery provider is configured.");
    }
}

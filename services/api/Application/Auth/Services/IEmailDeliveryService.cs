namespace MaintenX.Api.Application.Auth.Services;

/// <summary>
/// Outbound transactional email delivery abstraction for identity verification and tenant invitations.
/// </summary>
public interface IEmailDeliveryService
{
    Task SendEmailVerificationAsync(
        string recipientEmail,
        string verificationToken,
        DateTime expiresAtUtc,
        CancellationToken cancellationToken = default);
}

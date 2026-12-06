namespace MaintenX.Api.Application.Auth.Services;

using MaintenX.Api.Application.Auth.Contracts;

public interface IEmailVerificationService
{
    Task<EmailVerificationRequestResult> RequestVerificationAsync(
        Guid userId,
        string? clientIp,
        CancellationToken cancellationToken = default);

    Task<EmailVerificationConfirmResult> ConfirmVerificationAsync(
        ConfirmEmailVerificationRequest request,
        string? clientIp,
        CancellationToken cancellationToken = default);
}

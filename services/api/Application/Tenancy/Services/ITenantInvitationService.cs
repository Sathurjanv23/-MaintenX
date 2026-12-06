namespace MaintenX.Api.Application.Tenancy.Services;

using MaintenX.Api.Application.Tenancy.Contracts;

/// <summary>
/// Application service managing tenant membership invitation creation, acceptance, and revocation.
/// </summary>
public interface ITenantInvitationService
{
    Task<CreateTenantInvitationResult> CreateInvitationAsync(
        CreateTenantInvitationRequest request,
        CancellationToken cancellationToken = default);

    Task<AcceptTenantInvitationResult> AcceptInvitationAsync(
        AcceptTenantInvitationRequest request,
        CancellationToken cancellationToken = default);

    Task<AcceptTenantInvitationResult> RevokeInvitationAsync(
        Guid invitationId,
        CancellationToken cancellationToken = default);
}

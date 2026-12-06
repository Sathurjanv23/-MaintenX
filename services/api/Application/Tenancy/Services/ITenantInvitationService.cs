namespace MaintenX.Api.Application.Tenancy.Services;

using MaintenX.Api.Application.Tenancy.Contracts;

/// <summary>
/// Application service managing tenant membership invitation creation and acceptance.
/// </summary>
public interface ITenantInvitationService
{
    Task<CreateTenantInvitationResult> CreateInvitationAsync(
        CreateTenantInvitationRequest request,
        CancellationToken cancellationToken = default);
}

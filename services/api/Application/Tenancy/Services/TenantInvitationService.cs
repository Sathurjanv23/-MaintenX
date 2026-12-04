namespace MaintenX.Api.Application.Tenancy.Services;

using System.Data;
using System.Security.Cryptography;
using System.Text;
using MaintenX.Api.Application.Authorization.Services;
using MaintenX.Api.Application.Tenancy.Contracts;
using MaintenX.Api.Domain.Authorization;
using MaintenX.Api.Domain.Tenants;
using MaintenX.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

/// <summary>
/// Authoritative application service for creating tenant membership invitations.
/// Enforces <c>tenant.members.invite</c> via <see cref="ITenantPermissionEvaluator"/> and
/// role hierarchy boundaries via <see cref="TenantPrivilegeRules.CanInviteWithRole"/>.
/// </summary>
public sealed class TenantInvitationService : ITenantInvitationService
{
    private const int MinExpiryHours = 1;
    private const int MaxExpiryHours = 720;

    private readonly MaintenXDbContext _dbContext;
    private readonly ITenantPermissionEvaluator _permissionEvaluator;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<TenantInvitationService> _logger;

    public TenantInvitationService(
        MaintenXDbContext dbContext,
        ITenantPermissionEvaluator permissionEvaluator,
        TimeProvider timeProvider,
        ILogger<TenantInvitationService> logger)
    {
        _dbContext = dbContext ?? throw new ArgumentNullException(nameof(dbContext));
        _permissionEvaluator = permissionEvaluator ?? throw new ArgumentNullException(nameof(permissionEvaluator));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    /// <inheritdoc />
    public async Task<CreateTenantInvitationResult> CreateInvitationAsync(
        CreateTenantInvitationRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();

        if (string.IsNullOrWhiteSpace(request.InviteeEmail))
        {
            return CreateTenantInvitationResult.BadRequest("Invitee email is required.");
        }

        var normalizedEmail = request.InviteeEmail.Trim().ToLowerInvariant();
        if (normalizedEmail.Length > 256 || !normalizedEmail.Contains('@'))
        {
            return CreateTenantInvitationResult.BadRequest("Invitee email must be a valid email address.");
        }

        if (request.ExpiryHours < MinExpiryHours || request.ExpiryHours > MaxExpiryHours)
        {
            return CreateTenantInvitationResult.BadRequest($"ExpiryHours must be between {MinExpiryHours} and {MaxExpiryHours}.");
        }

        // 1. Evaluate caller authorization via ITenantPermissionEvaluator
        var eval = await _permissionEvaluator.EvaluateAsync(
            PermissionCatalog.Tenant.MembersInvite,
            cancellationToken: cancellationToken);

        if (!eval.IsAllowed || !eval.UserId.HasValue || !eval.TenantId.HasValue || !eval.MembershipId.HasValue)
        {
            return CreateTenantInvitationResult.Forbidden(
                eval.DenialReason ?? "Caller is not authorized to invite members to this tenant.");
        }

        var tenantId = eval.TenantId.Value;
        var actorUserId = eval.UserId.Value;
        var actorMembershipId = eval.MembershipId.Value;

        try
        {
            var strategy = _dbContext.Database.CreateExecutionStrategy();
            return await strategy.ExecuteAsync(async () =>
            {
                await using var tx = await _dbContext.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);

                var tenant = await _dbContext.Tenants
                    .AsNoTracking()
                    .FirstOrDefaultAsync(t => t.Id == tenantId, cancellationToken);

                if (tenant is null || tenant.Status != TenantStatus.Active)
                {
                    await tx.RollbackAsync(cancellationToken);
                    return CreateTenantInvitationResult.Forbidden("Tenant must be active to issue invitations.");
                }

                var actorMembership = await _dbContext.TenantMemberships
                    .AsNoTracking()
                    .IgnoreQueryFilters()
                    .FirstOrDefaultAsync(m => m.Id == actorMembershipId && m.TenantId == tenantId, cancellationToken);

                var privilegeCheck = TenantPrivilegeRules.CanInviteWithRole(actorMembership, request.Role, tenant.Status);
                if (!privilegeCheck.IsAllowed)
                {
                    await tx.RollbackAsync(cancellationToken);
                    return CreateTenantInvitationResult.Forbidden(privilegeCheck.DenialReason ?? "Role invitation denied.");
                }

                // Check if user with that email already holds a non-revoked membership in this tenant
                var existingMember = await (
                    from m in _dbContext.TenantMemberships.AsNoTracking().IgnoreQueryFilters()
                    join u in _dbContext.Users.AsNoTracking() on m.UserId equals u.Id
                    where m.TenantId == tenantId
                          && u.Email == normalizedEmail
                          && m.Status != TenantMembershipStatus.Revoked
                    select m.Id
                ).AnyAsync(cancellationToken);

                if (existingMember)
                {
                    await tx.RollbackAsync(cancellationToken);
                    return CreateTenantInvitationResult.Conflict("User is already an active or pending member of this tenant.", "ALREADY_MEMBER");
                }

                var pendingExists = await _dbContext.TenantInvitations
                    .AsNoTracking()
                    .IgnoreQueryFilters()
                    .AnyAsync(i => i.TenantId == tenantId
                                   && i.InviteeEmail == normalizedEmail
                                   && i.Status == TenantInvitationStatus.Pending,
                        cancellationToken);

                if (pendingExists)
                {
                    await tx.RollbackAsync(cancellationToken);
                    return CreateTenantInvitationResult.Conflict("A pending invitation already exists for this email address.", "INVITATION_EXISTS");
                }

                var utcNow = _timeProvider.GetUtcNow().UtcDateTime;
                var rawTokenBytes = RandomNumberGenerator.GetBytes(32);
                var rawToken = Convert.ToBase64String(rawTokenBytes)
                    .Replace('+', '-')
                    .Replace('/', '_')
                    .TrimEnd('=');
                var tokenHash = ComputeTokenHash(rawToken);

                var invitation = TenantInvitation.Create(
                    tenantId,
                    normalizedEmail,
                    request.Role,
                    tokenHash,
                    actorUserId,
                    utcNow,
                    utcNow.AddHours(request.ExpiryHours));

                var auditEvent = TenantAuditEvent.Create(
                    tenantId,
                    actorUserId,
                    "TenantInvitationCreated",
                    "None",
                    TenantInvitationStatus.Pending.ToString(),
                    $"Invited '{normalizedEmail}' with role '{request.Role}'",
                    utcNow);

                _dbContext.TenantInvitations.Add(invitation);
                _dbContext.TenantAuditEvents.Add(auditEvent);

                await _dbContext.SaveChangesAsync(cancellationToken);
                await tx.CommitAsync(cancellationToken);

                _logger.LogInformation(
                    "Security Audit: TenantInvitationCreated [InvitationId={InvitationId}, TenantId={TenantId}, ActorUserId={ActorUserId}, Role={Role}]",
                    invitation.Id, tenantId, actorUserId, request.Role);

                return CreateTenantInvitationResult.Success(
                    new TenantInvitationResponse(
                        invitation.Id,
                        invitation.TenantId,
                        invitation.InviteeEmail,
                        invitation.InvitedRole.ToString(),
                        invitation.Status.ToString(),
                        invitation.InvitedByUserId,
                        invitation.ExpiresAtUtc,
                        invitation.CreatedAtUtc,
                        invitation.Version),
                    rawToken);
            });
        }
        catch (DbUpdateException ex)
        {
            _dbContext.ChangeTracker.Clear();
            _logger.LogWarning(ex, "Conflict creating tenant invitation for Tenant {TenantId}.", tenantId);
            return CreateTenantInvitationResult.Conflict("A pending invitation already exists for this email address.", "INVITATION_EXISTS");
        }
    }

    public static string ComputeTokenHash(string rawToken)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(rawToken));
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }
}

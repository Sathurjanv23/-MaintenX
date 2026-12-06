namespace MaintenX.Api.Application.Tenancy.Services;

using System.Data;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using MaintenX.Api.Application.Authorization.Services;
using MaintenX.Api.Application.Tenancy.Contracts;
using MaintenX.Api.Domain.Auth;
using MaintenX.Api.Domain.Authorization;
using MaintenX.Api.Domain.Tenants;
using MaintenX.Api.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

/// <summary>
/// Authoritative application service for creating, accepting, and revoking tenant membership invitations.
/// </summary>
public sealed class TenantInvitationService : ITenantInvitationService
{
    private const int MinExpiryHours = 1;
    private const int MaxExpiryHours = 720;

    private readonly MaintenXDbContext _dbContext;
    private readonly ITenantPermissionEvaluator _permissionEvaluator;
    private readonly IHttpContextAccessor _httpContextAccessor;
    private readonly IAuthenticationService _authenticationService;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<TenantInvitationService> _logger;

    public TenantInvitationService(
        MaintenXDbContext dbContext,
        ITenantPermissionEvaluator permissionEvaluator,
        IHttpContextAccessor httpContextAccessor,
        IAuthenticationService authenticationService,
        TimeProvider timeProvider,
        ILogger<TenantInvitationService> logger)
    {
        _dbContext = dbContext ?? throw new ArgumentNullException(nameof(dbContext));
        _permissionEvaluator = permissionEvaluator ?? throw new ArgumentNullException(nameof(permissionEvaluator));
        _httpContextAccessor = httpContextAccessor ?? throw new ArgumentNullException(nameof(httpContextAccessor));
        _authenticationService = authenticationService ?? throw new ArgumentNullException(nameof(authenticationService));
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

    /// <inheritdoc />
    public async Task<AcceptTenantInvitationResult> AcceptInvitationAsync(
        AcceptTenantInvitationRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();

        if (string.IsNullOrWhiteSpace(request.Token))
        {
            return AcceptTenantInvitationResult.BadRequest("Invitation token is required.");
        }

        // 1. Authenticate caller strictly from Bearer scheme (tenant-neutral)
        var httpContext = _httpContextAccessor.HttpContext;
        if (httpContext is null)
        {
            return AcceptTenantInvitationResult.Forbidden("Missing HTTP request context.");
        }

        var authResult = await _authenticationService.AuthenticateAsync(httpContext, JwtBearerDefaults.AuthenticationScheme);
        if (!authResult.Succeeded ||
            authResult.Ticket is null ||
            !string.Equals(authResult.Ticket.AuthenticationScheme, JwtBearerDefaults.AuthenticationScheme, StringComparison.Ordinal) ||
            authResult.Principal is null)
        {
            return AcceptTenantInvitationResult.Forbidden("Valid Bearer authentication is required to accept an invitation.");
        }

        var authenticatedIdentities = authResult.Principal.Identities.Where(i => i.IsAuthenticated).ToList();
        if (authenticatedIdentities.Count != 1)
        {
            return AcceptTenantInvitationResult.Forbidden("Ambiguous authenticated identity.");
        }

        var identity = authenticatedIdentities[0];
        if (!TryGetSingleGuidClaim(identity, out var userId, ClaimTypes.NameIdentifier, JwtRegisteredClaimNames.Sub, "sub") ||
            !TryGetSingleGuidClaim(identity, out var sessionId, JwtRegisteredClaimNames.Sid, "sid") ||
            !TryGetSingleStringClaim(identity, "sst", out var securityStamp))
        {
            return AcceptTenantInvitationResult.Forbidden("Invalid authentication claims.");
        }

        var utcNow = _timeProvider.GetUtcNow().UtcDateTime;

        var user = await _dbContext.Users
            .AsNoTracking()
            .FirstOrDefaultAsync(u => u.Id == userId, cancellationToken);

        if (user is null || user.Status != UserStatus.Active || !FixedTimeEquals(user.SecurityStamp, securityStamp))
        {
            return AcceptTenantInvitationResult.Forbidden("User account is not eligible.");
        }

        var isEmailVerified = await _dbContext.EmailVerificationTokens
            .AsNoTracking()
            .AnyAsync(t => t.UserId == userId
                           && t.Email == user.Email
                           && t.VerifiedAtUtc != null
                           && t.RevokedAtUtc == null,
                cancellationToken);

        if (!isEmailVerified)
        {
            _logger.LogWarning(
                "Security Audit: User {UserId} attempted to accept an invitation without verified email ownership.",
                userId);
            return AcceptTenantInvitationResult.Forbidden(
                "Verified email ownership is required before accepting a tenant invitation.",
                "EMAIL_NOT_VERIFIED");
        }

        var sessionValid = await _dbContext.UserSessions
            .AsNoTracking()
            .AnyAsync(s => s.Id == sessionId
                           && s.UserId == userId
                           && s.RevokedAtUtc == null
                           && s.ExpiresAtUtc > utcNow,
                cancellationToken);

        if (!sessionValid)
        {
            return AcceptTenantInvitationResult.Forbidden("Authentication session is invalid or expired.");
        }

        var tokenHash = ComputeTokenHash(request.Token.Trim());

        try
        {
            var strategy = _dbContext.Database.CreateExecutionStrategy();
            return await strategy.ExecuteAsync(async () =>
            {
                await using var tx = await _dbContext.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);

                var invitation = await _dbContext.TenantInvitations
                    .IgnoreQueryFilters()
                    .FirstOrDefaultAsync(i => i.TokenHash == tokenHash, cancellationToken);

                if (invitation is null)
                {
                    await tx.RollbackAsync(cancellationToken);
                    return AcceptTenantInvitationResult.NotFound("Invitation was not found.");
                }

                // Serialize concurrent acceptances for this invitation
                var lockKey = BitConverter.ToInt64(invitation.Id.ToByteArray(), 0);
                await _dbContext.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock({lockKey});", cancellationToken);

                await _dbContext.Entry(invitation).ReloadAsync(cancellationToken);

                if (invitation.Status == TenantInvitationStatus.Accepted)
                {
                    await tx.RollbackAsync(cancellationToken);
                    return AcceptTenantInvitationResult.Conflict("Invitation has already been accepted.", "INVITATION_ALREADY_ACCEPTED");
                }

                if (invitation.Status == TenantInvitationStatus.Revoked)
                {
                    await tx.RollbackAsync(cancellationToken);
                    return AcceptTenantInvitationResult.Conflict("Invitation has been revoked.", "INVITATION_REVOKED");
                }

                if (invitation.Status == TenantInvitationStatus.Expired || utcNow >= invitation.ExpiresAtUtc)
                {
                    if (invitation.Status == TenantInvitationStatus.Pending)
                    {
                        using (_dbContext.CreatePrivilegedTenantBypassScope("expire-tenant-invitation"))
                        {
                            invitation.MarkExpired(utcNow);
                            await _dbContext.SaveChangesAsync(cancellationToken);
                            await tx.CommitAsync(cancellationToken);
                        }
                    }
                    else
                    {
                        await tx.RollbackAsync(cancellationToken);
                    }

                    return AcceptTenantInvitationResult.BadRequest("Invitation has expired.", "INVITATION_EXPIRED");
                }

                if (!string.Equals(user.Email, invitation.InviteeEmail, StringComparison.OrdinalIgnoreCase))
                {
                    await tx.RollbackAsync(cancellationToken);
                    _logger.LogWarning(
                        "Security Audit: User {UserId} attempted to accept invitation {InvitationId} belonging to another email.",
                        userId, invitation.Id);
                    return AcceptTenantInvitationResult.Forbidden("Invitation email does not match the authenticated user.");
                }

                var tenant = await _dbContext.Tenants
                    .AsNoTracking()
                    .FirstOrDefaultAsync(t => t.Id == invitation.TenantId, cancellationToken);

                if (tenant is null || tenant.Status != TenantStatus.Active)
                {
                    await tx.RollbackAsync(cancellationToken);
                    return AcceptTenantInvitationResult.Forbidden("Target tenant organization is not active.");
                }

                var alreadyMember = await _dbContext.TenantMemberships
                    .AsNoTracking()
                    .IgnoreQueryFilters()
                    .AnyAsync(m => m.TenantId == invitation.TenantId
                                   && m.UserId == userId
                                   && m.Status != TenantMembershipStatus.Revoked,
                        cancellationToken);

                if (alreadyMember)
                {
                    await tx.RollbackAsync(cancellationToken);
                    return AcceptTenantInvitationResult.Conflict("User is already a member of this tenant.", "ALREADY_MEMBER");
                }

                invitation.Accept(userId, utcNow);

                var membership = TenantMembership.Create(
                    invitation.TenantId,
                    userId,
                    invitation.InvitedRole,
                    TenantMembershipStatus.Active);

                var auditEvent = TenantAuditEvent.Create(
                    invitation.TenantId,
                    userId,
                    "TenantInvitationAccepted",
                    "Pending",
                    TenantMembershipStatus.Active.ToString(),
                    $"Accepted invitation {invitation.Id} with role '{invitation.InvitedRole}'",
                    utcNow);

                using (_dbContext.CreatePrivilegedTenantBypassScope("accept-tenant-invitation"))
                {
                    _dbContext.TenantMemberships.Add(membership);
                    _dbContext.TenantAuditEvents.Add(auditEvent);
                    await _dbContext.SaveChangesAsync(cancellationToken);
                }

                await tx.CommitAsync(cancellationToken);

                return AcceptTenantInvitationResult.Success(new TenantMembershipResponse(
                    membership.Id,
                    membership.TenantId,
                    membership.UserId,
                    membership.Role.ToString(),
                    membership.Status.ToString(),
                    membership.CreatedAtUtc,
                    membership.UpdatedAtUtc));
            });
        }
        catch (DbUpdateConcurrencyException)
        {
            _dbContext.ChangeTracker.Clear();
            return AcceptTenantInvitationResult.Conflict("Invitation was concurrently modified.", "CONCURRENCY_CONFLICT");
        }
    }

    /// <inheritdoc />
    public async Task<AcceptTenantInvitationResult> RevokeInvitationAsync(
        Guid invitationId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (invitationId == Guid.Empty)
        {
            return AcceptTenantInvitationResult.BadRequest("Invitation ID cannot be empty.");
        }

        var eval = await _permissionEvaluator.EvaluateAsync(
            PermissionCatalog.Tenant.MembersInvite,
            cancellationToken: cancellationToken);

        if (!eval.IsAllowed || !eval.UserId.HasValue || !eval.TenantId.HasValue)
        {
            return AcceptTenantInvitationResult.Forbidden(
                eval.DenialReason ?? "Caller is not authorized to revoke invitations.");
        }

        var tenantId = eval.TenantId.Value;
        var actorUserId = eval.UserId.Value;
        var utcNow = _timeProvider.GetUtcNow().UtcDateTime;

        var invitation = await _dbContext.TenantInvitations
            .FirstOrDefaultAsync(i => i.Id == invitationId && i.TenantId == tenantId, cancellationToken);

        if (invitation is null)
        {
            return AcceptTenantInvitationResult.NotFound();
        }

        if (invitation.Status != TenantInvitationStatus.Pending)
        {
            return AcceptTenantInvitationResult.Conflict($"Cannot revoke invitation in status '{invitation.Status}'.");
        }

        invitation.Revoke(actorUserId, utcNow);

        var auditEvent = TenantAuditEvent.Create(
            tenantId,
            actorUserId,
            "TenantInvitationRevoked",
            TenantInvitationStatus.Pending.ToString(),
            TenantInvitationStatus.Revoked.ToString(),
            $"Revoked invitation {invitation.Id} for '{invitation.InviteeEmail}'",
            utcNow);

        _dbContext.TenantAuditEvents.Add(auditEvent);
        await _dbContext.SaveChangesAsync(cancellationToken);

        return AcceptTenantInvitationResult.BadRequest("Invitation revoked.", "INVITATION_REVOKED");
    }

    public static string ComputeTokenHash(string rawToken)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(rawToken));
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }

    private static bool TryGetSingleGuidClaim(ClaimsIdentity identity, out Guid result, params string[] claimTypes)
    {
        result = Guid.Empty;
        var matchedValues = identity.Claims
            .Where(c => claimTypes.Contains(c.Type, StringComparer.OrdinalIgnoreCase))
            .Select(c => c.Value)
            .Distinct(StringComparer.Ordinal)
            .ToList();

        return matchedValues.Count == 1 && Guid.TryParse(matchedValues[0], out result) && result != Guid.Empty;
    }

    private static bool TryGetSingleStringClaim(ClaimsIdentity identity, string claimType, out string value)
    {
        value = string.Empty;
        var matchedValues = identity.Claims
            .Where(c => string.Equals(c.Type, claimType, StringComparison.OrdinalIgnoreCase))
            .Select(c => c.Value)
            .ToList();

        if (matchedValues.Count != 1 || string.IsNullOrWhiteSpace(matchedValues[0]))
        {
            return false;
        }

        value = matchedValues[0];
        return true;
    }

    private static bool FixedTimeEquals(string left, string right)
    {
        var leftBytes = Encoding.UTF8.GetBytes(left);
        var rightBytes = Encoding.UTF8.GetBytes(right);
        return CryptographicOperations.FixedTimeEquals(leftBytes, rightBytes);
    }
}

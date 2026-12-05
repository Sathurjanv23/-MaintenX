namespace MaintenX.Api.Application.Authorization.Services;

using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using MaintenX.Api.Application.Authorization.Contracts;
using MaintenX.Api.Application.Tenancy.Context;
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
/// Authoritative server-side implementation of <see cref="ITenantPermissionEvaluator"/>.
/// Enforces fail-closed, database-backed verification of:
/// 1. Registered tenant-scoped permission (strictly rejects platform-scoped or unknown permissions).
/// 2. Verified Bearer authentication provenance and single identity claims (sub, sid, sst).
/// 3. Active user account eligibility and current SecurityStamp.
/// 4. Active, unrevoked, unexpired user session.
/// 5. Active verified tenant context matching any expected tenant ID (rejects wrong-tenant access).
/// 6. Active tenant operational status and genuine active TenantMembership in PostgreSQL (rejects stale/revoked/suspended or artificial memberships).
/// 7. Role capability eligibility in <see cref="TenantRolePermissionMap"/>.
/// </summary>
public sealed class TenantPermissionEvaluator : ITenantPermissionEvaluator
{
    private readonly IHttpContextAccessor _httpContextAccessor;
    private readonly IAuthenticationService _authenticationService;
    private readonly ITenantContextAccessor _tenantContextAccessor;
    private readonly MaintenXDbContext _dbContext;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<TenantPermissionEvaluator> _logger;

    public TenantPermissionEvaluator(
        IHttpContextAccessor httpContextAccessor,
        IAuthenticationService authenticationService,
        ITenantContextAccessor tenantContextAccessor,
        MaintenXDbContext dbContext,
        TimeProvider timeProvider,
        ILogger<TenantPermissionEvaluator> logger)
    {
        _httpContextAccessor = httpContextAccessor ?? throw new ArgumentNullException(nameof(httpContextAccessor));
        _authenticationService = authenticationService ?? throw new ArgumentNullException(nameof(authenticationService));
        _tenantContextAccessor = tenantContextAccessor ?? throw new ArgumentNullException(nameof(tenantContextAccessor));
        _dbContext = dbContext ?? throw new ArgumentNullException(nameof(dbContext));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    /// <inheritdoc />
    public async Task<PermissionEvaluationResult> EvaluateAsync(
        PermissionKey? permission,
        Guid? expectedTenantId = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        // 1. Validate requested permission is registered and strictly Tenant-scoped
        if (permission is null ||
            permission.Scope != AuthorizationScopeKind.Tenant ||
            !PermissionCatalog.IsRegistered(permission))
        {
            return PermissionEvaluationResult.DenyTenant("InvalidOrUnregisteredTenantPermission", permission);
        }

        // 2. Require active HttpContext and verified TenantContext
        var httpContext = _httpContextAccessor.HttpContext;
        if (httpContext is null)
        {
            return PermissionEvaluationResult.DenyTenant("MissingHttpContext", permission);
        }

        var tenantContext = _tenantContextAccessor.Current;
        if (tenantContext is null)
        {
            return PermissionEvaluationResult.DenyTenant("MissingTenantContext", permission);
        }

        if (expectedTenantId.HasValue && expectedTenantId.Value != tenantContext.TenantId)
        {
            _logger.LogWarning(
                "Tenant permission evaluation denied: expected TenantId {ExpectedTenantId} does not match active TenantContext {ActiveTenantId}.",
                expectedTenantId.Value, tenantContext.TenantId);
            return PermissionEvaluationResult.DenyTenant("WrongTenantContext", permission, expectedTenantId);
        }

        // 3. Obtain authentication provenance exclusively from the configured Bearer scheme
        var authResult = await _authenticationService.AuthenticateAsync(
            httpContext,
            JwtBearerDefaults.AuthenticationScheme);

        cancellationToken.ThrowIfCancellationRequested();

        if (!authResult.Succeeded ||
            authResult.Ticket is null ||
            !string.Equals(authResult.Ticket.AuthenticationScheme, JwtBearerDefaults.AuthenticationScheme, StringComparison.Ordinal) ||
            authResult.Principal is null)
        {
            return PermissionEvaluationResult.DenyTenant("UnauthenticatedBearerContext", permission, tenantContext.TenantId);
        }

        var authenticatedIdentities = authResult.Principal.Identities
            .Where(i => i.IsAuthenticated)
            .ToList();

        if (authenticatedIdentities.Count != 1 || string.IsNullOrWhiteSpace(authenticatedIdentities[0].AuthenticationType))
        {
            return PermissionEvaluationResult.DenyTenant("AmbiguousAuthenticatedIdentities", permission, tenantContext.TenantId);
        }

        var identity = authenticatedIdentities[0];

        if (!TryGetSingleGuidClaim(identity, out var userId, ClaimTypes.NameIdentifier, JwtRegisteredClaimNames.Sub, "sub"))
        {
            return PermissionEvaluationResult.DenyTenant("InvalidOrAmbiguousUserClaim", permission, tenantContext.TenantId);
        }

        if (userId != tenantContext.UserId)
        {
            return PermissionEvaluationResult.DenyTenant("TenantContextUserMismatch", permission, tenantContext.TenantId);
        }

        if (!TryGetSingleGuidClaim(identity, out var sessionId, JwtRegisteredClaimNames.Sid, "sid"))
        {
            return PermissionEvaluationResult.DenyTenant("InvalidOrAmbiguousSessionClaim", permission, tenantContext.TenantId);
        }

        if (!TryGetSingleStringClaim(identity, "sst", out var securityStamp))
        {
            return PermissionEvaluationResult.DenyTenant("InvalidOrAmbiguousSecurityStampClaim", permission, tenantContext.TenantId);
        }

        // 4. Verify authoritative User eligibility and SecurityStamp
        var user = await _dbContext.Users
            .AsNoTracking()
            .Where(u => u.Id == userId)
            .Select(u => new { u.Id, u.Status, u.SecurityStamp })
            .FirstOrDefaultAsync(cancellationToken);

        if (user is null || user.Status != UserStatus.Active || !FixedTimeEquals(user.SecurityStamp, securityStamp))
        {
            return PermissionEvaluationResult.DenyTenant("IneligibleAccountOrSecurityStampMismatch", permission, tenantContext.TenantId);
        }

        // 5. Verify authoritative UserSession validity
        var utcNow = _timeProvider.GetUtcNow().UtcDateTime;
        var session = await _dbContext.UserSessions
            .AsNoTracking()
            .Where(s => s.Id == sessionId)
            .Select(s => new { s.Id, s.UserId, s.RevokedAtUtc, s.ExpiresAtUtc })
            .FirstOrDefaultAsync(cancellationToken);

        if (session is null ||
            session.UserId != userId ||
            session.RevokedAtUtc is not null ||
            session.ExpiresAtUtc <= utcNow)
        {
            return PermissionEvaluationResult.DenyTenant("InvalidOrExpiredSession", permission, tenantContext.TenantId);
        }

        // 6. Verify authoritative Tenant status and genuine active TenantMembership in DB
        var tenant = await _dbContext.Tenants
            .AsNoTracking()
            .Where(t => t.Id == tenantContext.TenantId)
            .Select(t => new { t.Id, t.Status })
            .FirstOrDefaultAsync(cancellationToken);

        if (tenant is null || tenant.Status != TenantStatus.Active)
        {
            return PermissionEvaluationResult.DenyTenant("TenantNotActive", permission, tenantContext.TenantId);
        }

        var membership = await _dbContext.TenantMemberships
            .AsNoTracking()
            .IgnoreQueryFilters()
            .Where(m => m.Id == tenantContext.MembershipId
                        && m.TenantId == tenantContext.TenantId
                        && m.UserId == userId
                        && m.Status == TenantMembershipStatus.Active)
            .Select(m => new { m.Id, m.Role, m.Status })
            .FirstOrDefaultAsync(cancellationToken);

        if (membership is null)
        {
            _logger.LogWarning(
                "Tenant permission evaluation denied: no genuine active membership {MembershipId} for User {UserId} in Tenant {TenantId}.",
                tenantContext.MembershipId, userId, tenantContext.TenantId);
            return PermissionEvaluationResult.DenyTenant("InactiveOrMissingMembership", permission, tenantContext.TenantId);
        }

        // 7. Evaluate role capability against TenantRolePermissionMap
        if (!TenantRolePermissionMap.HasPermission(membership.Role, permission))
        {
            return PermissionEvaluationResult.DenyTenant("InsufficientTenantRolePermissions", permission, tenantContext.TenantId);
        }

        return PermissionEvaluationResult.AllowTenant(
            userId,
            tenantContext.TenantId,
            membership.Id,
            membership.Role,
            permission);
    }

    private static bool TryGetSingleGuidClaim(ClaimsIdentity identity, out Guid result, params string[] claimTypes)
    {
        result = Guid.Empty;
        var matchedValues = identity.Claims
            .Where(c => claimTypes.Contains(c.Type, StringComparer.OrdinalIgnoreCase))
            .Select(c => c.Value)
            .Distinct(StringComparer.Ordinal)
            .ToList();

        if (matchedValues.Count != 1)
        {
            return false;
        }

        return Guid.TryParse(matchedValues[0], out result) && result != Guid.Empty;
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

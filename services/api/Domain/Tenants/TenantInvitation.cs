namespace MaintenX.Api.Domain.Tenants;

/// <summary>
/// Tenant-scoped invitation entity authorizing a prospective member to join a specific tenant organization
/// with a pre-approved non-Owner role. Raw invitation tokens are never persisted; only SHA-256 hashes are stored.
/// </summary>
public sealed class TenantInvitation : ITenantEntity
{
    public Guid Id { get; private set; }
    public Guid TenantId { get; private set; }
    public string InviteeEmail { get; private set; } = string.Empty;
    public TenantMembershipRole InvitedRole { get; private set; }
    public string TokenHash { get; private set; } = string.Empty;
    public TenantInvitationStatus Status { get; private set; }
    public Guid InvitedByUserId { get; private set; }
    public Guid? AcceptedByUserId { get; private set; }
    public DateTime? AcceptedAtUtc { get; private set; }
    public Guid? RevokedByUserId { get; private set; }
    public DateTime? RevokedAtUtc { get; private set; }
    public DateTime ExpiresAtUtc { get; private set; }
    public DateTime CreatedAtUtc { get; private set; }
    public DateTime UpdatedAtUtc { get; private set; }
    public long Version { get; private set; }

    private TenantInvitation()
    {
    }

    public static TenantInvitation Create(
        Guid tenantId,
        string inviteeEmail,
        TenantMembershipRole invitedRole,
        string tokenHash,
        Guid invitedByUserId,
        DateTime utcNow,
        DateTime expiresAtUtc)
    {
        if (tenantId == Guid.Empty)
        {
            throw new ArgumentException("TenantId cannot be empty.", nameof(tenantId));
        }

        if (string.IsNullOrWhiteSpace(inviteeEmail))
        {
            throw new ArgumentException("InviteeEmail cannot be empty.", nameof(inviteeEmail));
        }

        var normalizedEmail = inviteeEmail.Trim().ToLowerInvariant();
        if (normalizedEmail.Length > 256 || !normalizedEmail.Contains('@'))
        {
            throw new ArgumentException("InviteeEmail must be a valid email address.", nameof(inviteeEmail));
        }

        if (!Enum.IsDefined(invitedRole) || invitedRole == TenantMembershipRole.Owner)
        {
            throw new ArgumentException("Invitations cannot grant the Owner role.", nameof(invitedRole));
        }

        if (string.IsNullOrWhiteSpace(tokenHash) || tokenHash.Trim().Length != 64)
        {
            throw new ArgumentException("TokenHash must be a 64-character SHA-256 hex digest.", nameof(tokenHash));
        }

        if (invitedByUserId == Guid.Empty)
        {
            throw new ArgumentException("InvitedByUserId cannot be empty.", nameof(invitedByUserId));
        }

        if (expiresAtUtc <= utcNow)
        {
            throw new ArgumentException("ExpiresAtUtc must be strictly in the future.", nameof(expiresAtUtc));
        }

        return new TenantInvitation
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            InviteeEmail = normalizedEmail,
            InvitedRole = invitedRole,
            TokenHash = tokenHash.Trim().ToLowerInvariant(),
            Status = TenantInvitationStatus.Pending,
            InvitedByUserId = invitedByUserId,
            ExpiresAtUtc = expiresAtUtc,
            CreatedAtUtc = utcNow,
            UpdatedAtUtc = utcNow,
            Version = 1
        };
    }

    public void Accept(Guid userId, DateTime utcNow)
    {
        if (userId == Guid.Empty)
        {
            throw new ArgumentException("UserId cannot be empty.", nameof(userId));
        }

        if (Status != TenantInvitationStatus.Pending)
        {
            throw new InvalidOperationException($"Cannot accept invitation in status '{Status}'.");
        }

        if (utcNow >= ExpiresAtUtc)
        {
            throw new InvalidOperationException("Cannot accept an expired invitation.");
        }

        Status = TenantInvitationStatus.Accepted;
        AcceptedByUserId = userId;
        AcceptedAtUtc = utcNow;
        UpdatedAtUtc = utcNow;
        Version++;
    }

    public void Revoke(Guid actorUserId, DateTime utcNow)
    {
        if (actorUserId == Guid.Empty)
        {
            throw new ArgumentException("ActorUserId cannot be empty.", nameof(actorUserId));
        }

        if (Status != TenantInvitationStatus.Pending)
        {
            throw new InvalidOperationException($"Cannot revoke invitation in status '{Status}'.");
        }

        Status = TenantInvitationStatus.Revoked;
        RevokedByUserId = actorUserId;
        RevokedAtUtc = utcNow;
        UpdatedAtUtc = utcNow;
        Version++;
    }

    public void MarkExpired(DateTime utcNow)
    {
        if (Status != TenantInvitationStatus.Pending)
        {
            return;
        }

        Status = TenantInvitationStatus.Expired;
        UpdatedAtUtc = utcNow;
        Version++;
    }
}

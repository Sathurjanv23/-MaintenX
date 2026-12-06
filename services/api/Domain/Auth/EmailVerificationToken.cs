namespace MaintenX.Api.Domain.Auth;

/// <summary>
/// Represents a single-use, time-bounded email ownership verification token hash
/// bound to a specific user and normalized email address.
/// </summary>
public sealed class EmailVerificationToken
{
    public static readonly TimeSpan DefaultLifetime = TimeSpan.FromHours(24);

    public Guid Id { get; private set; }

    public Guid UserId { get; private set; }

    public string Email { get; private set; } = string.Empty;

    public byte[] TokenHash { get; private set; } = Array.Empty<byte>();

    public DateTime CreatedAtUtc { get; private set; }

    public DateTime ExpiresAtUtc { get; private set; }

    public DateTime? VerifiedAtUtc { get; private set; }

    public DateTime? RevokedAtUtc { get; private set; }

    public long Version { get; private set; }

    public EmailVerificationToken()
    {
    }

    public static EmailVerificationToken Create(
        Guid userId,
        string email,
        byte[] tokenHash,
        DateTime utcNow,
        TimeSpan? lifetime = null)
    {
        if (userId == Guid.Empty)
        {
            throw new ArgumentException("User ID cannot be empty.", nameof(userId));
        }

        var normalizedEmail = User.NormalizeAndValidateEmail(email);

        if (tokenHash is null || tokenHash.Length != 32)
        {
            throw new ArgumentException("Token hash must be a 32-byte SHA-256 digest.", nameof(tokenHash));
        }

        var effectiveLifetime = lifetime ?? DefaultLifetime;
        if (effectiveLifetime <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(lifetime), "Token lifetime must be positive.");
        }

        return new EmailVerificationToken
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            Email = normalizedEmail,
            TokenHash = (byte[])tokenHash.Clone(),
            CreatedAtUtc = utcNow,
            ExpiresAtUtc = utcNow.Add(effectiveLifetime),
            VerifiedAtUtc = null,
            RevokedAtUtc = null,
            Version = 1
        };
    }

    public bool IsActive(DateTime utcNow) =>
        !VerifiedAtUtc.HasValue && !RevokedAtUtc.HasValue && ExpiresAtUtc > utcNow;

    public void MarkVerified(DateTime utcNow)
    {
        if (VerifiedAtUtc.HasValue)
        {
            throw new InvalidOperationException("Email verification token has already been used.");
        }

        if (RevokedAtUtc.HasValue)
        {
            throw new InvalidOperationException("Email verification token has been revoked.");
        }

        if (utcNow >= ExpiresAtUtc)
        {
            throw new InvalidOperationException("Email verification token has expired.");
        }

        VerifiedAtUtc = utcNow;
        Version++;
    }

    public void Revoke(DateTime utcNow)
    {
        if (RevokedAtUtc.HasValue || VerifiedAtUtc.HasValue)
        {
            return;
        }

        RevokedAtUtc = utcNow;
        Version++;
    }
}

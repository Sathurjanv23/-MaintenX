namespace MaintenX.UnitTests.Domain.Auth;

using MaintenX.Api.Domain.Auth;
using Xunit;

public sealed class EmailVerificationDomainTests
{
    [Fact]
    public void User_Create_StartsWithUnverifiedEmail()
    {
        var now = DateTime.UtcNow;
        var user = User.Create("user@example.com", "hash", UserStatus.Active, now);

        Assert.False(user.IsEmailVerified);
        Assert.Null(user.EmailVerifiedAtUtc);
    }

    [Fact]
    public void User_MarkEmailVerified_SetsTimestampAndIsIdempotent()
    {
        var now = DateTime.UtcNow;
        var user = User.Create("user@example.com", "hash", UserStatus.Active, now);
        var initialVersion = user.Version;

        user.MarkEmailVerified(now.AddMinutes(5));
        Assert.True(user.IsEmailVerified);
        Assert.Equal(now.AddMinutes(5), user.EmailVerifiedAtUtc);
        Assert.Equal(initialVersion + 1, user.Version);

        // Idempotent second call does not bump version or overwrite timestamp
        user.MarkEmailVerified(now.AddMinutes(10));
        Assert.Equal(now.AddMinutes(5), user.EmailVerifiedAtUtc);
        Assert.Equal(initialVersion + 1, user.Version);
    }

    [Fact]
    public void User_MarkEmailVerified_WhenSuspended_Throws()
    {
        var now = DateTime.UtcNow;
        var user = User.Create("user@example.com", "hash", UserStatus.Suspended, now);

        Assert.Throws<InvalidOperationException>(() => user.MarkEmailVerified(now));
    }

    [Fact]
    public void EmailVerificationToken_Lifecycle_EnforcesSingleUseAndExpiry()
    {
        var now = DateTime.UtcNow;
        var hash = new byte[32];
        hash[0] = 0xAB;

        var token = EmailVerificationToken.Create(Guid.NewGuid(), "User@Example.COM", hash, now);
        Assert.Equal("user@example.com", token.Email);
        Assert.True(token.IsActive(now.AddMinutes(1)));
        Assert.False(token.IsActive(now.AddHours(25)));

        token.MarkVerified(now.AddMinutes(2));
        Assert.False(token.IsActive(now.AddMinutes(3)));
        Assert.Throws<InvalidOperationException>(() => token.MarkVerified(now.AddMinutes(4)));
    }
}

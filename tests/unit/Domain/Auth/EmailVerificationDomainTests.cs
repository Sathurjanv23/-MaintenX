namespace MaintenX.UnitTests.Domain.Auth;

using MaintenX.Api.Domain.Auth;
using Xunit;

public sealed class EmailVerificationDomainTests
{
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
        Assert.NotNull(token.VerifiedAtUtc);
        Assert.False(token.IsActive(now.AddMinutes(3)));
        Assert.Throws<InvalidOperationException>(() => token.MarkVerified(now.AddMinutes(4)));
    }

    [Fact]
    public void EmailVerificationToken_Revoke_PreventsVerification()
    {
        var now = DateTime.UtcNow;
        var hash = new byte[32];
        hash[0] = 0xCD;

        var token = EmailVerificationToken.Create(Guid.NewGuid(), "user@example.com", hash, now);
        token.Revoke(now.AddMinutes(1));

        Assert.False(token.IsActive(now.AddMinutes(2)));
        Assert.Throws<InvalidOperationException>(() => token.MarkVerified(now.AddMinutes(2)));
    }
}

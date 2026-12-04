namespace MaintenX.UnitTests.Domain.Tenants;

using MaintenX.Api.Domain.Tenants;
using Xunit;

public class TenantInvitationDomainTests
{
    private static readonly string ValidHash = new('a', 64);

    [Fact]
    public void Create_NormalizesEmailAndTokenHash_AndStartsAtVersion1()
    {
        var now = DateTime.UtcNow;
        var tenantId = Guid.NewGuid();
        var inviterId = Guid.NewGuid();

        var invitation = TenantInvitation.Create(
            tenantId,
            "  User@Example.COM ",
            TenantMembershipRole.Member,
            ValidHash.ToUpperInvariant(),
            inviterId,
            now,
            now.AddDays(7));

        Assert.Equal("user@example.com", invitation.InviteeEmail);
        Assert.Equal(ValidHash, invitation.TokenHash);
        Assert.Equal(TenantInvitationStatus.Pending, invitation.Status);
        Assert.Equal(1, invitation.Version);
    }

    [Fact]
    public void Create_OwnerRole_ThrowsArgumentException()
    {
        var now = DateTime.UtcNow;
        Assert.Throws<ArgumentException>(() =>
            TenantInvitation.Create(
                Guid.NewGuid(),
                "user@example.com",
                TenantMembershipRole.Owner,
                ValidHash,
                Guid.NewGuid(),
                now,
                now.AddDays(1)));
    }

    [Fact]
    public void Accept_ValidPendingInvitation_TransitionsToAcceptedAndIncrementsVersion()
    {
        var now = DateTime.UtcNow;
        var invitation = TenantInvitation.Create(
            Guid.NewGuid(), "user@example.com", TenantMembershipRole.Administrator, ValidHash, Guid.NewGuid(), now, now.AddDays(3));

        var accepterId = Guid.NewGuid();
        invitation.Accept(accepterId, now.AddHours(1));

        Assert.Equal(TenantInvitationStatus.Accepted, invitation.Status);
        Assert.Equal(accepterId, invitation.AcceptedByUserId);
        Assert.Equal(2, invitation.Version);

        // Second accept fails
        Assert.Throws<InvalidOperationException>(() => invitation.Accept(accepterId, now.AddHours(2)));
    }

    [Fact]
    public void Accept_ExpiredInvitation_ThrowsInvalidOperationException()
    {
        var now = DateTime.UtcNow;
        var invitation = TenantInvitation.Create(
            Guid.NewGuid(), "user@example.com", TenantMembershipRole.Member, ValidHash, Guid.NewGuid(), now, now.AddHours(1));

        Assert.Throws<InvalidOperationException>(() => invitation.Accept(Guid.NewGuid(), now.AddHours(2)));
    }

    [Fact]
    public void Revoke_PendingInvitation_TransitionsToRevoked()
    {
        var now = DateTime.UtcNow;
        var invitation = TenantInvitation.Create(
            Guid.NewGuid(), "user@example.com", TenantMembershipRole.Member, ValidHash, Guid.NewGuid(), now, now.AddDays(1));

        var revokerId = Guid.NewGuid();
        invitation.Revoke(revokerId, now.AddMinutes(5));

        Assert.Equal(TenantInvitationStatus.Revoked, invitation.Status);
        Assert.Equal(revokerId, invitation.RevokedByUserId);
        Assert.Equal(2, invitation.Version);
    }
}

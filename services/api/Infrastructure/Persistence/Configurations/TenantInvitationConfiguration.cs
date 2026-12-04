namespace MaintenX.Api.Infrastructure.Persistence.Configurations;

using MaintenX.Api.Domain.Tenants;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

/// <summary>
/// EF Core configuration for <see cref="TenantInvitation"/> mapped to <c>platform.tenant_invitations</c>.
/// </summary>
public sealed class TenantInvitationConfiguration : IEntityTypeConfiguration<TenantInvitation>
{
    public void Configure(EntityTypeBuilder<TenantInvitation> builder)
    {
        builder.ToTable("tenant_invitations", "platform", t =>
        {
            t.HasCheckConstraint("ck_tenant_invitations_id_non_empty", "id <> '00000000-0000-0000-0000-000000000000'");
            t.HasCheckConstraint("ck_tenant_invitations_tenant_id_non_empty", "tenant_id <> '00000000-0000-0000-0000-000000000000'");
            t.HasCheckConstraint("ck_tenant_invitations_invited_by_non_empty", "invited_by_user_id <> '00000000-0000-0000-0000-000000000000'");
            t.HasCheckConstraint("ck_tenant_invitations_invited_role", "invited_role IN ('Administrator', 'Member')");
            t.HasCheckConstraint("ck_tenant_invitations_status", "status IN ('Pending', 'Accepted', 'Revoked', 'Expired')");
            t.HasCheckConstraint("ck_tenant_invitations_version_positive", "version >= 1");
        });

        builder.HasKey(i => i.Id).HasName("pk_tenant_invitations");

        builder.Property(i => i.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(i => i.TenantId).HasColumnName("tenant_id").IsRequired();
        builder.Property(i => i.InviteeEmail).HasColumnName("invitee_email").HasMaxLength(256).IsRequired();
        builder.Property(i => i.InvitedRole).HasColumnName("invited_role").HasMaxLength(32).HasConversion<string>().IsRequired();
        builder.Property(i => i.TokenHash).HasColumnName("token_hash").HasMaxLength(64).IsRequired();
        builder.Property(i => i.Status).HasColumnName("status").HasMaxLength(32).HasConversion<string>().IsRequired();
        builder.Property(i => i.InvitedByUserId).HasColumnName("invited_by_user_id").IsRequired();
        builder.Property(i => i.AcceptedByUserId).HasColumnName("accepted_by_user_id").IsRequired(false);
        builder.Property(i => i.AcceptedAtUtc).HasColumnName("accepted_at_utc").HasColumnType("timestamp with time zone").IsRequired(false);
        builder.Property(i => i.RevokedByUserId).HasColumnName("revoked_by_user_id").IsRequired(false);
        builder.Property(i => i.RevokedAtUtc).HasColumnName("revoked_at_utc").HasColumnType("timestamp with time zone").IsRequired(false);
        builder.Property(i => i.ExpiresAtUtc).HasColumnName("expires_at_utc").HasColumnType("timestamp with time zone").IsRequired();
        builder.Property(i => i.CreatedAtUtc).HasColumnName("created_at_utc").HasColumnType("timestamp with time zone").IsRequired();
        builder.Property(i => i.UpdatedAtUtc).HasColumnName("updated_at_utc").HasColumnType("timestamp with time zone").IsRequired();
        builder.Property(i => i.Version).HasColumnName("version").IsConcurrencyToken().IsRequired();

        builder.HasOne<Tenant>()
            .WithMany()
            .HasForeignKey(i => i.TenantId)
            .HasConstraintName("fk_tenant_invitations_tenants_tenant_id")
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(i => i.TokenHash)
            .IsUnique()
            .HasDatabaseName("ix_tenant_invitations_token_hash");

        builder.HasIndex(i => new { i.TenantId, i.InviteeEmail })
            .IsUnique()
            .HasFilter("status = 'Pending'")
            .HasDatabaseName("ix_tenant_invitations_tenant_email_pending");
    }
}

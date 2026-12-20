namespace MaintenX.Api.Infrastructure.Persistence.Configurations;

using MaintenX.Api.Domain.Vendors;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

public sealed class VendorContactGrantConfiguration : IEntityTypeConfiguration<VendorContactGrant>
{
    public void Configure(EntityTypeBuilder<VendorContactGrant> builder)
    {
        builder.ToTable("vendor_contact_grants", "platform");

        builder.HasKey(g => g.Id).HasName("pk_vendor_contact_grants");
        builder.Property(g => g.Id).HasColumnName("id").ValueGeneratedNever();

        builder.Property(g => g.TenantId).HasColumnName("tenant_id").IsRequired();
        builder.Property(g => g.VendorOrganizationId).HasColumnName("vendor_organization_id").IsRequired();
        builder.Property(g => g.UserId).HasColumnName("user_id").IsRequired();
        builder.Property(g => g.GrantedByUserId).HasColumnName("granted_by_user_id").IsRequired();
        builder.Property(g => g.Status).HasColumnName("status").HasConversion<string>().HasMaxLength(32).IsRequired();
        builder.Property(g => g.GrantedAtUtc).HasColumnName("granted_at_utc").HasColumnType("timestamp with time zone").IsRequired();
        builder.Property(g => g.ExpiresAtUtc).HasColumnName("expires_at_utc").HasColumnType("timestamp with time zone");
        builder.Property(g => g.RevokedAtUtc).HasColumnName("revoked_at_utc").HasColumnType("timestamp with time zone");
        builder.Property(g => g.Version).HasColumnName("version").IsConcurrencyToken().IsRequired();

        builder.HasIndex(g => new { g.TenantId, g.UserId, g.VendorOrganizationId })
            .HasDatabaseName("ix_vendor_contact_grants_tenant_user_vendor");

        builder.HasIndex(g => new { g.TenantId, g.VendorOrganizationId })
            .HasDatabaseName("ix_vendor_contact_grants_tenant_vendor");

        builder.HasOne<VendorOrganization>()
            .WithMany()
            .HasForeignKey(g => new { g.TenantId, g.VendorOrganizationId })
            .HasPrincipalKey(v => new { v.TenantId, v.Id })
            .HasConstraintName("fk_vendor_contact_grants_vendor")
            .OnDelete(DeleteBehavior.Restrict);
    }
}

namespace MaintenX.Api.Infrastructure.Persistence.Configurations;

using MaintenX.Api.Domain.Facilities;
using MaintenX.Api.Domain.Tenants;
using MaintenX.Api.Domain.WorkOrders;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

public sealed class TenantSiteAssignmentConfiguration : IEntityTypeConfiguration<TenantSiteAssignment>
{
    public void Configure(EntityTypeBuilder<TenantSiteAssignment> builder)
    {
        builder.ToTable("tenant_site_assignments", "platform", t =>
        {
            t.HasCheckConstraint("ck_tenant_site_assignments_id_non_empty", "id <> '00000000-0000-0000-0000-000000000000'");
            t.HasCheckConstraint("ck_tenant_site_assignments_tenant_id_non_empty", "tenant_id <> '00000000-0000-0000-0000-000000000000'");
            t.HasCheckConstraint("ck_tenant_site_assignments_version_positive", "version >= 1");
        });

        builder.HasKey(a => a.Id).HasName("pk_tenant_site_assignments");

        builder.Property(a => a.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(a => a.TenantId).HasColumnName("tenant_id").IsRequired();
        builder.Property(a => a.MembershipId).HasColumnName("membership_id").IsRequired();
        builder.Property(a => a.SiteId).HasColumnName("site_id").IsRequired();
        builder.Property(a => a.GrantedByUserId).HasColumnName("granted_by_user_id").IsRequired();
        builder.Property(a => a.GrantedAtUtc).HasColumnName("granted_at_utc").HasColumnType("timestamp with time zone").IsRequired();
        builder.Property(a => a.RevokedAtUtc).HasColumnName("revoked_at_utc").HasColumnType("timestamp with time zone").IsRequired(false);
        builder.Property(a => a.Version).HasColumnName("version").IsConcurrencyToken().IsRequired();

        builder.HasIndex(a => a.MembershipId)
            .HasDatabaseName("ix_tenant_site_assignments_membership_id");

        builder.HasIndex(a => new { a.TenantId, a.MembershipId })
            .HasDatabaseName("ix_tenant_site_assignments_tenant_id_membership_id");

        builder.HasIndex(a => new { a.TenantId, a.SiteId })
            .HasDatabaseName("ix_tenant_site_assignments_tenant_id_site_id");

        builder.HasIndex(a => new { a.TenantId, a.MembershipId, a.SiteId })
            .IsUnique()
            .HasFilter("revoked_at_utc IS NULL")
            .HasDatabaseName("ix_tenant_site_assignments_tenant_id_membership_id_site_id_active");

        builder.HasOne<TenantMembership>()
            .WithMany()
            .HasForeignKey(a => a.MembershipId)
            .HasPrincipalKey(m => m.Id)
            .HasConstraintName("fk_tenant_site_assignments_tenant_memberships_membership_id")
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<Site>()
            .WithMany()
            .HasForeignKey(a => new { a.TenantId, a.SiteId })
            .HasPrincipalKey(s => new { s.TenantId, s.Id })
            .HasConstraintName("fk_tenant_site_assignments_sites_tenant_id_site_id")
            .OnDelete(DeleteBehavior.Restrict);
    }
}

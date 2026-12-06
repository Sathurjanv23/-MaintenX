namespace MaintenX.Api.Infrastructure.Persistence.Configurations;

using MaintenX.Api.Domain.Facilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

public sealed class BuildingConfiguration : IEntityTypeConfiguration<Building>
{
    public void Configure(EntityTypeBuilder<Building> builder)
    {
        builder.ToTable("buildings", "platform", t =>
        {
            t.HasCheckConstraint("ck_buildings_id_non_empty", "id <> '00000000-0000-0000-0000-000000000000'");
            t.HasCheckConstraint("ck_buildings_tenant_id_non_empty", "tenant_id <> '00000000-0000-0000-0000-000000000000'");
            t.HasCheckConstraint("ck_buildings_status", "status IN ('Active', 'Archived')");
            t.HasCheckConstraint("ck_buildings_version_positive", "version >= 1");
        });

        builder.HasKey(b => b.Id).HasName("pk_buildings");
        builder.HasAlternateKey(b => new { b.TenantId, b.SiteId, b.Id }).HasName("ak_buildings_tenant_id_site_id_id");

        builder.Property(b => b.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(b => b.TenantId).HasColumnName("tenant_id").IsRequired();
        builder.Property(b => b.SiteId).HasColumnName("site_id").IsRequired();
        builder.Property(b => b.Code).HasColumnName("code").HasMaxLength(Site.MaxCodeLength).IsRequired();
        builder.Property(b => b.Name).HasColumnName("name").HasMaxLength(Site.MaxNameLength).IsRequired();
        builder.Property(b => b.Description).HasColumnName("description").HasMaxLength(Site.MaxDescriptionLength).IsRequired(false);
        builder.Property(b => b.Status).HasColumnName("status").HasMaxLength(32).HasConversion<string>().IsRequired();
        builder.Property(b => b.ArchivedAtUtc).HasColumnName("archived_at_utc").HasColumnType("timestamp with time zone").IsRequired(false);
        builder.Property(b => b.CreatedAtUtc).HasColumnName("created_at_utc").HasColumnType("timestamp with time zone").IsRequired();
        builder.Property(b => b.UpdatedAtUtc).HasColumnName("updated_at_utc").HasColumnType("timestamp with time zone").IsRequired();
        builder.Property(b => b.Version).HasColumnName("version").IsConcurrencyToken().IsRequired();

        builder.HasIndex(b => new { b.TenantId, b.SiteId, b.Code })
            .IsUnique()
            .HasDatabaseName("ix_buildings_tenant_id_site_id_code");

        builder.HasIndex(b => new { b.TenantId, b.SiteId, b.Status })
            .HasDatabaseName("ix_buildings_tenant_id_site_id_status");

        builder.HasOne<Site>()
            .WithMany()
            .HasForeignKey(b => new { b.TenantId, b.SiteId })
            .HasPrincipalKey(s => new { s.TenantId, s.Id })
            .HasConstraintName("fk_buildings_sites_tenant_id_site_id")
            .OnDelete(DeleteBehavior.Restrict);
    }
}

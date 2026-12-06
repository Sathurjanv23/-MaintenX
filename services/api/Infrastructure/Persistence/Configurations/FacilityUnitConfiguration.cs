namespace MaintenX.Api.Infrastructure.Persistence.Configurations;

using MaintenX.Api.Domain.Facilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

public sealed class FacilityUnitConfiguration : IEntityTypeConfiguration<FacilityUnit>
{
    public void Configure(EntityTypeBuilder<FacilityUnit> builder)
    {
        builder.ToTable("facility_units", "platform", t =>
        {
            t.HasCheckConstraint("ck_facility_units_id_non_empty", "id <> '00000000-0000-0000-0000-000000000000'");
            t.HasCheckConstraint("ck_facility_units_tenant_id_non_empty", "tenant_id <> '00000000-0000-0000-0000-000000000000'");
            t.HasCheckConstraint("ck_facility_units_status", "status IN ('Active', 'Archived')");
            t.HasCheckConstraint("ck_facility_units_version_positive", "version >= 1");
        });

        builder.HasKey(u => u.Id).HasName("pk_facility_units");
        builder.HasAlternateKey(u => new { u.TenantId, u.SiteId, u.BuildingId, u.FloorId, u.Id })
            .HasName("ak_facility_units_tenant_id_site_id_building_id_floor_id_id");

        builder.Property(u => u.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(u => u.TenantId).HasColumnName("tenant_id").IsRequired();
        builder.Property(u => u.SiteId).HasColumnName("site_id").IsRequired();
        builder.Property(u => u.BuildingId).HasColumnName("building_id").IsRequired();
        builder.Property(u => u.FloorId).HasColumnName("floor_id").IsRequired();
        builder.Property(u => u.Code).HasColumnName("code").HasMaxLength(Site.MaxCodeLength).IsRequired();
        builder.Property(u => u.Name).HasColumnName("name").HasMaxLength(Site.MaxNameLength).IsRequired();
        builder.Property(u => u.UnitType).HasColumnName("unit_type").HasMaxLength(FacilityUnit.MaxUnitTypeLength).IsRequired();
        builder.Property(u => u.Description).HasColumnName("description").HasMaxLength(Site.MaxDescriptionLength).IsRequired(false);
        builder.Property(u => u.Status).HasColumnName("status").HasMaxLength(32).HasConversion<string>().IsRequired();
        builder.Property(u => u.ArchivedAtUtc).HasColumnName("archived_at_utc").HasColumnType("timestamp with time zone").IsRequired(false);
        builder.Property(u => u.CreatedAtUtc).HasColumnName("created_at_utc").HasColumnType("timestamp with time zone").IsRequired();
        builder.Property(u => u.UpdatedAtUtc).HasColumnName("updated_at_utc").HasColumnType("timestamp with time zone").IsRequired();
        builder.Property(u => u.Version).HasColumnName("version").IsConcurrencyToken().IsRequired();

        builder.HasIndex(u => new { u.TenantId, u.FloorId, u.Code })
            .IsUnique()
            .HasDatabaseName("ix_facility_units_tenant_id_floor_id_code");

        builder.HasIndex(u => new { u.TenantId, u.FloorId, u.Status })
            .HasDatabaseName("ix_facility_units_tenant_id_floor_id_status");

        builder.HasIndex(u => new { u.TenantId, u.SiteId, u.BuildingId, u.FloorId })
            .HasDatabaseName("ix_facility_units_tenant_id_site_id_building_id_floor_id");

        builder.HasOne<Floor>()
            .WithMany()
            .HasForeignKey(u => new { u.TenantId, u.SiteId, u.BuildingId, u.FloorId })
            .HasPrincipalKey(f => new { f.TenantId, f.SiteId, f.BuildingId, f.Id })
            .HasConstraintName("fk_facility_units_floors_tenant_id_site_id_building_id_floor_id")
            .OnDelete(DeleteBehavior.Restrict);
    }
}

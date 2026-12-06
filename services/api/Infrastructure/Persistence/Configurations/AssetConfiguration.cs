namespace MaintenX.Api.Infrastructure.Persistence.Configurations;

using MaintenX.Api.Domain.Assets;
using MaintenX.Api.Domain.Facilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

public sealed class AssetConfiguration : IEntityTypeConfiguration<Asset>
{
    public void Configure(EntityTypeBuilder<Asset> builder)
    {
        builder.ToTable("assets", "platform", t =>
        {
            t.HasCheckConstraint("ck_assets_id_non_empty", "id <> '00000000-0000-0000-0000-000000000000'");
            t.HasCheckConstraint("ck_assets_tenant_id_non_empty", "tenant_id <> '00000000-0000-0000-0000-000000000000'");
            t.HasCheckConstraint("ck_assets_status", "status IN ('Operational', 'UnderMaintenance', 'OutOfService', 'Retired', 'Archived')");
            t.HasCheckConstraint("ck_assets_version_positive", "version >= 1");
            t.HasCheckConstraint("ck_assets_hierarchy_consistency", "(floor_id IS NULL OR building_id IS NOT NULL) AND (facility_unit_id IS NULL OR (floor_id IS NOT NULL AND building_id IS NOT NULL))");
            t.HasCheckConstraint("ck_assets_installation_after_purchase", "purchase_date IS NULL OR installation_date IS NULL OR installation_date >= purchase_date");
            t.HasCheckConstraint("ck_assets_warranty_date_order", "warranty_start_date IS NULL OR warranty_end_date IS NULL OR warranty_end_date >= warranty_start_date");
        });

        builder.HasKey(a => a.Id).HasName("pk_assets");
        builder.HasAlternateKey(a => new { a.TenantId, a.Id }).HasName("ak_assets_tenant_id_id");

        builder.Property(a => a.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(a => a.TenantId).HasColumnName("tenant_id").IsRequired();
        builder.Property(a => a.CategoryId).HasColumnName("category_id").IsRequired();
        builder.Property(a => a.AssetTag).HasColumnName("asset_tag").HasMaxLength(Asset.MaxAssetTagLength).IsRequired();
        builder.Property(a => a.Name).HasColumnName("name").HasMaxLength(Asset.MaxNameLength).IsRequired();
        builder.Property(a => a.Description).HasColumnName("description").HasMaxLength(Asset.MaxDescriptionLength).IsRequired(false);
        builder.Property(a => a.Manufacturer).HasColumnName("manufacturer").HasMaxLength(Asset.MaxManufacturerLength).IsRequired(false);
        builder.Property(a => a.ModelNumber).HasColumnName("model_number").HasMaxLength(Asset.MaxModelNumberLength).IsRequired(false);
        builder.Property(a => a.SerialNumber).HasColumnName("serial_number").HasMaxLength(Asset.MaxSerialNumberLength).IsRequired(false);

        builder.Property(a => a.SiteId).HasColumnName("site_id").IsRequired();
        builder.Property(a => a.BuildingId).HasColumnName("building_id").IsRequired(false);
        builder.Property(a => a.FloorId).HasColumnName("floor_id").IsRequired(false);
        builder.Property(a => a.FacilityUnitId).HasColumnName("facility_unit_id").IsRequired(false);

        builder.Property(a => a.PurchaseDate).HasColumnName("purchase_date").HasColumnType("date").IsRequired(false);
        builder.Property(a => a.InstallationDate).HasColumnName("installation_date").HasColumnType("date").IsRequired(false);
        builder.Property(a => a.WarrantyStartDate).HasColumnName("warranty_start_date").HasColumnType("date").IsRequired(false);
        builder.Property(a => a.WarrantyEndDate).HasColumnName("warranty_end_date").HasColumnType("date").IsRequired(false);
        builder.Property(a => a.WarrantyProvider).HasColumnName("warranty_provider").HasMaxLength(Asset.MaxWarrantyProviderLength).IsRequired(false);
        builder.Property(a => a.WarrantyNotes).HasColumnName("warranty_notes").HasMaxLength(Asset.MaxWarrantyNotesLength).IsRequired(false);

        builder.Property(a => a.Status).HasColumnName("status").HasMaxLength(32).HasConversion<string>().IsRequired();
        builder.Property(a => a.ArchivedAtUtc).HasColumnName("archived_at_utc").HasColumnType("timestamp with time zone").IsRequired(false);
        builder.Property(a => a.CreatedAtUtc).HasColumnName("created_at_utc").HasColumnType("timestamp with time zone").IsRequired();
        builder.Property(a => a.UpdatedAtUtc).HasColumnName("updated_at_utc").HasColumnType("timestamp with time zone").IsRequired();
        builder.Property(a => a.Version).HasColumnName("version").IsConcurrencyToken().IsRequired();

        builder.HasIndex(a => new { a.TenantId, a.AssetTag })
            .IsUnique()
            .HasDatabaseName("ix_assets_tenant_id_asset_tag");

        builder.HasIndex(a => new { a.TenantId, a.Status })
            .HasDatabaseName("ix_assets_tenant_id_status");

        builder.HasIndex(a => new { a.TenantId, a.CategoryId })
            .HasDatabaseName("ix_assets_tenant_id_category_id");

        builder.HasIndex(a => new { a.TenantId, a.SiteId })
            .HasDatabaseName("ix_assets_tenant_id_site_id");

        builder.HasIndex(a => new { a.TenantId, a.SiteId, a.BuildingId })
            .HasDatabaseName("ix_assets_tenant_id_site_id_building_id");

        builder.HasIndex(a => new { a.TenantId, a.SiteId, a.BuildingId, a.FloorId })
            .HasDatabaseName("ix_assets_tenant_id_site_id_building_id_floor_id");

        builder.HasIndex(a => new { a.TenantId, a.SiteId, a.BuildingId, a.FloorId, a.FacilityUnitId })
            .HasDatabaseName("ix_assets_tenant_id_site_id_building_id_floor_id_facility_unit_id");

        builder.HasIndex(a => new { a.TenantId, a.WarrantyEndDate })
            .HasDatabaseName("ix_assets_tenant_id_warranty_end_date");

        builder.HasOne<AssetCategory>()
            .WithMany()
            .HasForeignKey(a => new { a.TenantId, a.CategoryId })
            .HasPrincipalKey(c => new { c.TenantId, c.Id })
            .HasConstraintName("fk_assets_asset_categories_tenant_id_category_id")
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<Site>()
            .WithMany()
            .HasForeignKey(a => new { a.TenantId, a.SiteId })
            .HasPrincipalKey(s => new { s.TenantId, s.Id })
            .HasConstraintName("fk_assets_sites_tenant_id_site_id")
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<Building>()
            .WithMany()
            .HasForeignKey(a => new { a.TenantId, a.SiteId, a.BuildingId })
            .HasPrincipalKey(b => new { b.TenantId, b.SiteId, b.Id })
            .HasConstraintName("fk_assets_buildings_tenant_id_site_id_building_id")
            .IsRequired(false)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<Floor>()
            .WithMany()
            .HasForeignKey(a => new { a.TenantId, a.SiteId, a.BuildingId, a.FloorId })
            .HasPrincipalKey(f => new { f.TenantId, f.SiteId, f.BuildingId, f.Id })
            .HasConstraintName("fk_assets_floors_tenant_id_site_id_building_id_floor_id")
            .IsRequired(false)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<FacilityUnit>()
            .WithMany()
            .HasForeignKey(a => new { a.TenantId, a.SiteId, a.BuildingId, a.FloorId, a.FacilityUnitId })
            .HasPrincipalKey(u => new { u.TenantId, u.SiteId, u.BuildingId, u.FloorId, u.Id })
            .HasConstraintName("fk_assets_facility_units_tenant_id_site_id_building_id_floor_id_facility_unit_id")
            .IsRequired(false)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

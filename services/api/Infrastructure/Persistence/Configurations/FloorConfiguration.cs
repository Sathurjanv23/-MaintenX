namespace MaintenX.Api.Infrastructure.Persistence.Configurations;

using MaintenX.Api.Domain.Facilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

public sealed class FloorConfiguration : IEntityTypeConfiguration<Floor>
{
    public void Configure(EntityTypeBuilder<Floor> builder)
    {
        builder.ToTable("floors", "platform", t =>
        {
            t.HasCheckConstraint("ck_floors_id_non_empty", "id <> '00000000-0000-0000-0000-000000000000'");
            t.HasCheckConstraint("ck_floors_tenant_id_non_empty", "tenant_id <> '00000000-0000-0000-0000-000000000000'");
            t.HasCheckConstraint("ck_floors_number_range", $"floor_number >= {Floor.MinFloorNumber} AND floor_number <= {Floor.MaxFloorNumber}");
            t.HasCheckConstraint("ck_floors_status", "status IN ('Active', 'Archived')");
            t.HasCheckConstraint("ck_floors_version_positive", "version >= 1");
        });

        builder.HasKey(f => f.Id).HasName("pk_floors");
        builder.HasAlternateKey(f => new { f.TenantId, f.SiteId, f.BuildingId, f.Id })
            .HasName("ak_floors_tenant_id_site_id_building_id_id");

        builder.Property(f => f.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(f => f.TenantId).HasColumnName("tenant_id").IsRequired();
        builder.Property(f => f.SiteId).HasColumnName("site_id").IsRequired();
        builder.Property(f => f.BuildingId).HasColumnName("building_id").IsRequired();
        builder.Property(f => f.FloorNumber).HasColumnName("floor_number").IsRequired();
        builder.Property(f => f.Code).HasColumnName("code").HasMaxLength(Site.MaxCodeLength).IsRequired();
        builder.Property(f => f.Name).HasColumnName("name").HasMaxLength(Site.MaxNameLength).IsRequired();
        builder.Property(f => f.Description).HasColumnName("description").HasMaxLength(Site.MaxDescriptionLength).IsRequired(false);
        builder.Property(f => f.Status).HasColumnName("status").HasMaxLength(32).HasConversion<string>().IsRequired();
        builder.Property(f => f.ArchivedAtUtc).HasColumnName("archived_at_utc").HasColumnType("timestamp with time zone").IsRequired(false);
        builder.Property(f => f.CreatedAtUtc).HasColumnName("created_at_utc").HasColumnType("timestamp with time zone").IsRequired();
        builder.Property(f => f.UpdatedAtUtc).HasColumnName("updated_at_utc").HasColumnType("timestamp with time zone").IsRequired();
        builder.Property(f => f.Version).HasColumnName("version").IsConcurrencyToken().IsRequired();

        builder.HasIndex(f => new { f.TenantId, f.BuildingId, f.Code })
            .IsUnique()
            .HasDatabaseName("ix_floors_tenant_id_building_id_code");

        builder.HasIndex(f => new { f.TenantId, f.BuildingId, f.FloorNumber })
            .IsUnique()
            .HasDatabaseName("ix_floors_tenant_id_building_id_floor_number");

        builder.HasIndex(f => new { f.TenantId, f.SiteId, f.BuildingId })
            .HasDatabaseName("ix_floors_tenant_id_site_id_building_id");

        builder.HasOne<Building>()
            .WithMany()
            .HasForeignKey(f => new { f.TenantId, f.SiteId, f.BuildingId })
            .HasPrincipalKey(b => new { b.TenantId, b.SiteId, b.Id })
            .HasConstraintName("fk_floors_buildings_tenant_id_site_id_building_id")
            .OnDelete(DeleteBehavior.Restrict);
    }
}

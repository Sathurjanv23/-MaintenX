namespace MaintenX.Api.Infrastructure.Persistence.Configurations;

using MaintenX.Api.Domain.Assets;
using MaintenX.Api.Domain.Facilities;
using MaintenX.Api.Domain.MaintenanceSchedules;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

public sealed class EquipmentMeterReadingConfiguration : IEntityTypeConfiguration<EquipmentMeterReading>
{
    public void Configure(EntityTypeBuilder<EquipmentMeterReading> builder)
    {
        builder.ToTable("equipment_meter_readings", "platform", t =>
        {
            t.HasCheckConstraint("ck_equipment_meter_readings_id_non_empty", "id <> '00000000-0000-0000-0000-000000000000'");
            t.HasCheckConstraint("ck_equipment_meter_readings_tenant_id_non_empty", "tenant_id <> '00000000-0000-0000-0000-000000000000'");
            t.HasCheckConstraint("ck_equipment_meter_readings_unit", "unit IN ('OperatingHours', 'Cycles', 'Miles', 'Kilometers', 'UnitsProduced')");
            t.HasCheckConstraint("ck_equipment_meter_readings_kind", "reading_kind IN ('Cumulative', 'Incremental', 'Reset')");
            t.HasCheckConstraint("ck_equipment_meter_readings_raw_non_negative", "raw_value >= 0");
            t.HasCheckConstraint("ck_equipment_meter_readings_cumulative_non_negative", "cumulative_total >= 0");
            t.HasCheckConstraint("ck_equipment_meter_readings_epoch_positive", "epoch >= 1");
        });

        builder.HasKey(r => r.Id).HasName("pk_equipment_meter_readings");

        builder.Property(r => r.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(r => r.TenantId).HasColumnName("tenant_id").IsRequired();
        builder.Property(r => r.AssetId).HasColumnName("asset_id").IsRequired();
        builder.Property(r => r.SiteId).HasColumnName("site_id").IsRequired();
        builder.Property(r => r.Unit).HasColumnName("unit").HasMaxLength(32).HasConversion<string>().IsRequired();
        builder.Property(r => r.ReadingKind).HasColumnName("reading_kind").HasMaxLength(32).HasConversion<string>().IsRequired();
        builder.Property(r => r.RawValue).HasColumnName("raw_value").HasColumnType("numeric(18,4)").IsRequired();
        builder.Property(r => r.CumulativeTotal).HasColumnName("cumulative_total").HasColumnType("numeric(18,4)").IsRequired();
        builder.Property(r => r.Epoch).HasColumnName("epoch").IsRequired();
        builder.Property(r => r.IdempotencyKey).HasColumnName("idempotency_key").HasMaxLength(EquipmentMeterReading.MaxIdempotencyKeyLength).IsRequired(false);
        builder.Property(r => r.Notes).HasColumnName("notes").HasMaxLength(EquipmentMeterReading.MaxNotesLength).IsRequired(false);
        builder.Property(r => r.RecordedByUserId).HasColumnName("recorded_by_user_id").IsRequired();
        builder.Property(r => r.RecordedAtUtc).HasColumnName("recorded_at_utc").HasColumnType("timestamp with time zone").IsRequired();
        builder.Property(r => r.CreatedAtUtc).HasColumnName("created_at_utc").HasColumnType("timestamp with time zone").IsRequired();

        builder.HasIndex(r => new { r.TenantId, r.AssetId })
            .HasDatabaseName("ix_equipment_meter_readings_tenant_id_asset_id");

        builder.HasIndex(r => new { r.TenantId, r.SiteId })
            .HasDatabaseName("ix_equipment_meter_readings_tenant_id_site_id");

        builder.HasIndex(r => new { r.TenantId, r.AssetId, r.Unit, r.Epoch, r.RecordedAtUtc })
            .HasDatabaseName("ix_equipment_meter_readings_tenant_asset_unit_epoch_recorded");

        builder.HasIndex(r => new { r.TenantId, r.AssetId, r.IdempotencyKey })
            .IsUnique()
            .HasFilter("idempotency_key IS NOT NULL")
            .HasDatabaseName("ix_equipment_meter_readings_tenant_asset_idempotency");

        builder.HasOne<Asset>()
            .WithMany()
            .HasForeignKey(r => new { r.TenantId, r.AssetId })
            .HasPrincipalKey(a => new { a.TenantId, a.Id })
            .HasConstraintName("fk_equipment_meter_readings_assets_tenant_id_asset_id")
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<Site>()
            .WithMany()
            .HasForeignKey(r => new { r.TenantId, r.SiteId })
            .HasPrincipalKey(s => new { s.TenantId, s.Id })
            .HasConstraintName("fk_equipment_meter_readings_sites_tenant_id_site_id")
            .OnDelete(DeleteBehavior.Restrict);
    }
}

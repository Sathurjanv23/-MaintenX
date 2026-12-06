namespace MaintenX.Api.Infrastructure.Persistence.Configurations;

using MaintenX.Api.Domain.Assets;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

public sealed class AssetLifecycleHistoryConfiguration : IEntityTypeConfiguration<AssetLifecycleHistory>
{
    public void Configure(EntityTypeBuilder<AssetLifecycleHistory> builder)
    {
        builder.ToTable("asset_lifecycle_histories", "platform", t =>
        {
            t.HasCheckConstraint("ck_asset_lifecycle_histories_id_non_empty", "id <> '00000000-0000-0000-0000-000000000000'");
            t.HasCheckConstraint("ck_asset_lifecycle_histories_tenant_id_non_empty", "tenant_id <> '00000000-0000-0000-0000-000000000000'");
            t.HasCheckConstraint("ck_asset_lifecycle_histories_resulting_version_positive", "resulting_version >= 1");
        });

        builder.HasKey(h => h.Id).HasName("pk_asset_lifecycle_histories");

        builder.Property(h => h.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(h => h.TenantId).HasColumnName("tenant_id").IsRequired();
        builder.Property(h => h.AssetId).HasColumnName("asset_id").IsRequired();
        builder.Property(h => h.ActorUserId).HasColumnName("actor_user_id").IsRequired();
        builder.Property(h => h.Action).HasColumnName("action").HasMaxLength(32).HasConversion<string>().IsRequired();
        builder.Property(h => h.PreviousStatus).HasColumnName("previous_status").HasMaxLength(32).HasConversion<string>().IsRequired(false);
        builder.Property(h => h.ResultingStatus).HasColumnName("resulting_status").HasMaxLength(32).HasConversion<string>().IsRequired();

        builder.Property(h => h.PreviousSiteId).HasColumnName("previous_site_id").IsRequired(false);
        builder.Property(h => h.PreviousBuildingId).HasColumnName("previous_building_id").IsRequired(false);
        builder.Property(h => h.PreviousFloorId).HasColumnName("previous_floor_id").IsRequired(false);
        builder.Property(h => h.PreviousFacilityUnitId).HasColumnName("previous_facility_unit_id").IsRequired(false);

        builder.Property(h => h.ResultingSiteId).HasColumnName("resulting_site_id").IsRequired();
        builder.Property(h => h.ResultingBuildingId).HasColumnName("resulting_building_id").IsRequired(false);
        builder.Property(h => h.ResultingFloorId).HasColumnName("resulting_floor_id").IsRequired(false);
        builder.Property(h => h.ResultingFacilityUnitId).HasColumnName("resulting_facility_unit_id").IsRequired(false);

        builder.Property(h => h.Reason).HasColumnName("reason").HasMaxLength(AssetLifecycleHistory.MaxReasonLength).IsRequired(false);
        builder.Property(h => h.OccurredAtUtc).HasColumnName("occurred_at_utc").HasColumnType("timestamp with time zone").IsRequired();
        builder.Property(h => h.ResultingVersion).HasColumnName("resulting_version").IsRequired();
        builder.Property(h => h.CorrelationId).HasColumnName("correlation_id").HasMaxLength(AssetLifecycleHistory.MaxCorrelationIdLength).IsRequired(false);

        builder.HasIndex(h => new { h.TenantId, h.AssetId })
            .HasDatabaseName("ix_asset_lifecycle_histories_tenant_id_asset_id");

        builder.HasIndex(h => new { h.TenantId, h.AssetId, h.OccurredAtUtc })
            .HasDatabaseName("ix_asset_lifecycle_histories_tenant_id_asset_id_occurred_at_utc");

        builder.HasOne<Asset>()
            .WithMany()
            .HasForeignKey(h => new { h.TenantId, h.AssetId })
            .HasPrincipalKey(a => new { a.TenantId, a.Id })
            .HasConstraintName("fk_asset_lifecycle_histories_assets_tenant_id_asset_id")
            .OnDelete(DeleteBehavior.Restrict);
    }
}

namespace MaintenX.Api.Infrastructure.Persistence.Configurations;

using MaintenX.Api.Domain.Assets;
using MaintenX.Api.Domain.Tenants;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

public sealed class AssetCategoryConfiguration : IEntityTypeConfiguration<AssetCategory>
{
    public void Configure(EntityTypeBuilder<AssetCategory> builder)
    {
        builder.ToTable("asset_categories", "platform", t =>
        {
            t.HasCheckConstraint("ck_asset_categories_id_non_empty", "id <> '00000000-0000-0000-0000-000000000000'");
            t.HasCheckConstraint("ck_asset_categories_tenant_id_non_empty", "tenant_id <> '00000000-0000-0000-0000-000000000000'");
            t.HasCheckConstraint("ck_asset_categories_status", "status IN ('Active', 'Archived')");
            t.HasCheckConstraint("ck_asset_categories_version_positive", "version >= 1");
        });

        builder.HasKey(c => c.Id).HasName("pk_asset_categories");
        builder.HasAlternateKey(c => new { c.TenantId, c.Id }).HasName("ak_asset_categories_tenant_id_id");

        builder.Property(c => c.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(c => c.TenantId).HasColumnName("tenant_id").IsRequired();
        builder.Property(c => c.Code).HasColumnName("code").HasMaxLength(AssetCategory.MaxCodeLength).IsRequired();
        builder.Property(c => c.Name).HasColumnName("name").HasMaxLength(AssetCategory.MaxNameLength).IsRequired();
        builder.Property(c => c.Description).HasColumnName("description").HasMaxLength(AssetCategory.MaxDescriptionLength).IsRequired(false);
        builder.Property(c => c.Status).HasColumnName("status").HasMaxLength(32).HasConversion<string>().IsRequired();
        builder.Property(c => c.ArchivedAtUtc).HasColumnName("archived_at_utc").HasColumnType("timestamp with time zone").IsRequired(false);
        builder.Property(c => c.CreatedAtUtc).HasColumnName("created_at_utc").HasColumnType("timestamp with time zone").IsRequired();
        builder.Property(c => c.UpdatedAtUtc).HasColumnName("updated_at_utc").HasColumnType("timestamp with time zone").IsRequired();
        builder.Property(c => c.Version).HasColumnName("version").IsConcurrencyToken().IsRequired();

        builder.HasIndex(c => new { c.TenantId, c.Code })
            .IsUnique()
            .HasDatabaseName("ix_asset_categories_tenant_id_code");

        builder.HasIndex(c => new { c.TenantId, c.Status })
            .HasDatabaseName("ix_asset_categories_tenant_id_status");

        builder.HasOne<Tenant>()
            .WithMany()
            .HasForeignKey(c => c.TenantId)
            .HasConstraintName("fk_asset_categories_tenants_tenant_id")
            .OnDelete(DeleteBehavior.Restrict);
    }
}

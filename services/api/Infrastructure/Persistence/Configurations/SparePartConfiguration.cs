namespace MaintenX.Api.Infrastructure.Persistence.Configurations;

using MaintenX.Api.Domain.Inventory;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

public sealed class SparePartConfiguration : IEntityTypeConfiguration<SparePart>
{
    public void Configure(EntityTypeBuilder<SparePart> builder)
    {
        builder.ToTable("spare_parts", "platform");

        builder.HasKey(p => p.Id).HasName("pk_spare_parts");
        builder.Property(p => p.Id).HasColumnName("id").ValueGeneratedNever();
        builder.HasAlternateKey(p => new { p.TenantId, p.Id }).HasName("ak_spare_parts_tenant_id");

        builder.Property(p => p.TenantId).HasColumnName("tenant_id").IsRequired();
        builder.Property(p => p.Sku).HasColumnName("sku").HasMaxLength(SparePart.MaxSkuLength).IsRequired();
        builder.Property(p => p.Name).HasColumnName("name").HasMaxLength(SparePart.MaxNameLength).IsRequired();
        builder.Property(p => p.Description).HasColumnName("description").HasMaxLength(SparePart.MaxDescriptionLength);
        builder.Property(p => p.UnitOfMeasure).HasColumnName("unit_of_measure").HasMaxLength(SparePart.MaxUnitLength).IsRequired();
        builder.Property(p => p.UnitCost).HasColumnName("unit_cost").HasPrecision(18, 4).IsRequired();
        builder.Property(p => p.ReorderPoint).HasColumnName("reorder_point").HasPrecision(18, 4).IsRequired();
        builder.Property(p => p.Status).HasColumnName("status").HasConversion<string>().HasMaxLength(32).IsRequired();
        builder.Property(p => p.CreatedAtUtc).HasColumnName("created_at_utc").HasColumnType("timestamp with time zone").IsRequired();
        builder.Property(p => p.UpdatedAtUtc).HasColumnName("updated_at_utc").HasColumnType("timestamp with time zone").IsRequired();
        builder.Property(p => p.Version).HasColumnName("version").IsConcurrencyToken().IsRequired();

        builder.HasIndex(p => new { p.TenantId, p.Sku })
            .IsUnique()
            .HasDatabaseName("ix_spare_parts_tenant_sku_unique");
    }
}

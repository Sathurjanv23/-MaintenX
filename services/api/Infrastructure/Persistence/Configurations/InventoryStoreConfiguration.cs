namespace MaintenX.Api.Infrastructure.Persistence.Configurations;

using MaintenX.Api.Domain.Facilities;
using MaintenX.Api.Domain.Inventory;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

public sealed class InventoryStoreConfiguration : IEntityTypeConfiguration<InventoryStore>
{
    public void Configure(EntityTypeBuilder<InventoryStore> builder)
    {
        builder.ToTable("inventory_stores", "platform");

        builder.HasKey(s => s.Id).HasName("pk_inventory_stores");
        builder.Property(s => s.Id).HasColumnName("id").ValueGeneratedNever();
        builder.HasAlternateKey(s => new { s.TenantId, s.Id }).HasName("ak_inventory_stores_tenant_id");

        builder.Property(s => s.TenantId).HasColumnName("tenant_id").IsRequired();
        builder.Property(s => s.SiteId).HasColumnName("site_id").IsRequired();
        builder.Property(s => s.Code).HasColumnName("code").HasMaxLength(InventoryStore.MaxCodeLength).IsRequired();
        builder.Property(s => s.Name).HasColumnName("name").HasMaxLength(InventoryStore.MaxNameLength).IsRequired();
        builder.Property(s => s.Description).HasColumnName("description").HasMaxLength(500);
        builder.Property(s => s.Status).HasColumnName("status").HasConversion<string>().HasMaxLength(32).IsRequired();
        builder.Property(s => s.CreatedAtUtc).HasColumnName("created_at_utc").HasColumnType("timestamp with time zone").IsRequired();
        builder.Property(s => s.UpdatedAtUtc).HasColumnName("updated_at_utc").HasColumnType("timestamp with time zone").IsRequired();
        builder.Property(s => s.Version).HasColumnName("version").IsConcurrencyToken().IsRequired();

        builder.HasIndex(s => new { s.TenantId, s.Code })
            .IsUnique()
            .HasDatabaseName("ix_inventory_stores_tenant_code_unique");

        builder.HasIndex(s => new { s.TenantId, s.SiteId })
            .HasDatabaseName("ix_inventory_stores_tenant_site");

        builder.HasOne<Site>()
            .WithMany()
            .HasForeignKey(s => new { s.TenantId, s.SiteId })
            .HasPrincipalKey(site => new { site.TenantId, site.Id })
            .HasConstraintName("fk_inventory_stores_site")
            .OnDelete(DeleteBehavior.Restrict);
    }
}

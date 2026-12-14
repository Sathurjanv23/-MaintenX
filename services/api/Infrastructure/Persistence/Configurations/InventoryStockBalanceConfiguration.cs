namespace MaintenX.Api.Infrastructure.Persistence.Configurations;

using MaintenX.Api.Domain.Inventory;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

public sealed class InventoryStockBalanceConfiguration : IEntityTypeConfiguration<InventoryStockBalance>
{
    public void Configure(EntityTypeBuilder<InventoryStockBalance> builder)
    {
        builder.ToTable("inventory_stock_balances", "platform", t =>
        {
            t.HasCheckConstraint("ck_inventory_balances_on_hand_non_negative", "on_hand_quantity >= 0");
            t.HasCheckConstraint("ck_inventory_balances_reserved_non_negative", "reserved_quantity >= 0");
            t.HasCheckConstraint("ck_inventory_balances_reserved_le_on_hand", "reserved_quantity <= on_hand_quantity");
        });

        builder.HasKey(b => b.Id).HasName("pk_inventory_stock_balances");
        builder.Property(b => b.Id).HasColumnName("id").ValueGeneratedNever();

        builder.Property(b => b.TenantId).HasColumnName("tenant_id").IsRequired();
        builder.Property(b => b.StoreId).HasColumnName("store_id").IsRequired();
        builder.Property(b => b.PartId).HasColumnName("part_id").IsRequired();
        builder.Property(b => b.OnHandQuantity).HasColumnName("on_hand_quantity").HasPrecision(18, 4).IsRequired();
        builder.Property(b => b.ReservedQuantity).HasColumnName("reserved_quantity").HasPrecision(18, 4).IsRequired();
        builder.Property(b => b.UpdatedAtUtc).HasColumnName("updated_at_utc").HasColumnType("timestamp with time zone").IsRequired();
        builder.Property(b => b.Version).HasColumnName("version").IsConcurrencyToken().IsRequired();

        builder.Ignore(b => b.AvailableQuantity);

        builder.HasIndex(b => new { b.TenantId, b.StoreId, b.PartId })
            .IsUnique()
            .HasDatabaseName("ix_inventory_balances_tenant_store_part_unique");

        builder.HasIndex(b => new { b.TenantId, b.PartId })
            .HasDatabaseName("ix_inventory_balances_tenant_part");

        builder.HasOne<InventoryStore>()
            .WithMany()
            .HasForeignKey(b => new { b.TenantId, b.StoreId })
            .HasPrincipalKey(s => new { s.TenantId, s.Id })
            .HasConstraintName("fk_inventory_stock_balances_store")
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<SparePart>()
            .WithMany()
            .HasForeignKey(b => new { b.TenantId, b.PartId })
            .HasPrincipalKey(p => new { p.TenantId, p.Id })
            .HasConstraintName("fk_inventory_stock_balances_part")
            .OnDelete(DeleteBehavior.Restrict);
    }
}

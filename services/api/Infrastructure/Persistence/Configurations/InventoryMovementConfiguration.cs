namespace MaintenX.Api.Infrastructure.Persistence.Configurations;

using MaintenX.Api.Domain.Inventory;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

public sealed class InventoryMovementConfiguration : IEntityTypeConfiguration<InventoryMovement>
{
    public void Configure(EntityTypeBuilder<InventoryMovement> builder)
    {
        builder.ToTable("inventory_movements", "platform", t =>
        {
            t.HasCheckConstraint("ck_inventory_movements_qty_positive", "quantity > 0");
        });

        builder.HasKey(m => m.Id).HasName("pk_inventory_movements");
        builder.Property(m => m.Id).HasColumnName("id").ValueGeneratedNever();

        builder.Property(m => m.TenantId).HasColumnName("tenant_id").IsRequired();
        builder.Property(m => m.StoreId).HasColumnName("store_id").IsRequired();
        builder.Property(m => m.PartId).HasColumnName("part_id").IsRequired();
        builder.Property(m => m.MovementType).HasColumnName("movement_type").HasConversion<string>().HasMaxLength(32).IsRequired();
        builder.Property(m => m.Quantity).HasColumnName("quantity").HasPrecision(18, 4).IsRequired();
        builder.Property(m => m.UnitCostSnapshot).HasColumnName("unit_cost_snapshot").HasPrecision(18, 4).IsRequired();
        builder.Property(m => m.TotalCostSnapshot).HasColumnName("total_cost_snapshot").HasPrecision(18, 4).IsRequired();
        builder.Property(m => m.BalanceAfterOnHand).HasColumnName("balance_after_on_hand").HasPrecision(18, 4).IsRequired();
        builder.Property(m => m.IdempotencyKey).HasColumnName("idempotency_key").HasMaxLength(InventoryMovement.MaxIdempotencyKeyLength).IsRequired();
        builder.Property(m => m.WorkOrderId).HasColumnName("work_order_id");
        builder.Property(m => m.TransferPairId).HasColumnName("transfer_pair_id");
        builder.Property(m => m.ReversedMovementId).HasColumnName("reversed_movement_id");
        builder.Property(m => m.Notes).HasColumnName("notes").HasMaxLength(InventoryMovement.MaxNotesLength);
        builder.Property(m => m.ActorUserId).HasColumnName("actor_user_id").IsRequired();
        builder.Property(m => m.CreatedAtUtc).HasColumnName("created_at_utc").HasColumnType("timestamp with time zone").IsRequired();

        builder.HasIndex(m => new { m.TenantId, m.StoreId, m.IdempotencyKey })
            .IsUnique()
            .HasDatabaseName("ix_inventory_movements_tenant_store_idempotency_unique");

        builder.HasIndex(m => new { m.TenantId, m.PartId })
            .HasDatabaseName("ix_inventory_movements_tenant_part");

        builder.HasIndex(m => new { m.TenantId, m.WorkOrderId })
            .HasDatabaseName("ix_inventory_movements_tenant_work_order");

        builder.HasOne<InventoryStore>()
            .WithMany()
            .HasForeignKey(m => new { m.TenantId, m.StoreId })
            .HasPrincipalKey(s => new { s.TenantId, s.Id })
            .HasConstraintName("fk_inventory_movements_store")
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<SparePart>()
            .WithMany()
            .HasForeignKey(m => new { m.TenantId, m.PartId })
            .HasPrincipalKey(p => new { p.TenantId, p.Id })
            .HasConstraintName("fk_inventory_movements_part")
            .OnDelete(DeleteBehavior.Restrict);
    }
}

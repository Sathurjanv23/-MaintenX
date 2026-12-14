namespace MaintenX.Api.Infrastructure.Persistence.Configurations;

using MaintenX.Api.Domain.Inventory;
using MaintenX.Api.Domain.WorkOrders;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

public sealed class WorkOrderPartReservationConfiguration : IEntityTypeConfiguration<WorkOrderPartReservation>
{
    public void Configure(EntityTypeBuilder<WorkOrderPartReservation> builder)
    {
        builder.ToTable("work_order_part_reservations", "platform");

        builder.HasKey(r => r.Id).HasName("pk_work_order_part_reservations");
        builder.Property(r => r.Id).HasColumnName("id").ValueGeneratedNever();

        builder.Property(r => r.TenantId).HasColumnName("tenant_id").IsRequired();
        builder.Property(r => r.WorkOrderId).HasColumnName("work_order_id").IsRequired();
        builder.Property(r => r.StoreId).HasColumnName("store_id").IsRequired();
        builder.Property(r => r.PartId).HasColumnName("part_id").IsRequired();
        builder.Property(r => r.ReservedQuantity).HasColumnName("reserved_quantity").HasPrecision(18, 4).IsRequired();
        builder.Property(r => r.ConsumedQuantity).HasColumnName("consumed_quantity").HasPrecision(18, 4).IsRequired();
        builder.Property(r => r.UnitCostSnapshot).HasColumnName("unit_cost_snapshot").HasPrecision(18, 4).IsRequired();
        builder.Property(r => r.Status).HasColumnName("status").HasConversion<string>().HasMaxLength(32).IsRequired();
        builder.Property(r => r.CreatedByUserId).HasColumnName("created_by_user_id").IsRequired();
        builder.Property(r => r.CreatedAtUtc).HasColumnName("created_at_utc").HasColumnType("timestamp with time zone").IsRequired();
        builder.Property(r => r.UpdatedAtUtc).HasColumnName("updated_at_utc").HasColumnType("timestamp with time zone").IsRequired();
        builder.Property(r => r.Version).HasColumnName("version").IsConcurrencyToken().IsRequired();

        builder.Ignore(r => r.RemainingQuantity);

        builder.HasIndex(r => new { r.TenantId, r.WorkOrderId })
            .HasDatabaseName("ix_wo_part_res_tenant_wo");

        builder.HasIndex(r => new { r.TenantId, r.StoreId })
            .HasDatabaseName("ix_wo_part_res_tenant_store");

        builder.HasIndex(r => new { r.TenantId, r.PartId })
            .HasDatabaseName("ix_wo_part_res_tenant_part");

        builder.HasOne<WorkOrder>()
            .WithMany()
            .HasForeignKey(r => new { r.TenantId, r.WorkOrderId })
            .HasPrincipalKey(w => new { w.TenantId, w.Id })
            .HasConstraintName("fk_wo_part_res_work_order")
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<InventoryStore>()
            .WithMany()
            .HasForeignKey(r => new { r.TenantId, r.StoreId })
            .HasPrincipalKey(s => new { s.TenantId, s.Id })
            .HasConstraintName("fk_wo_part_res_store")
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<SparePart>()
            .WithMany()
            .HasForeignKey(r => new { r.TenantId, r.PartId })
            .HasPrincipalKey(p => new { p.TenantId, p.Id })
            .HasConstraintName("fk_wo_part_res_part")
            .OnDelete(DeleteBehavior.Restrict);
    }
}

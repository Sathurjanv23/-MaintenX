namespace MaintenX.Api.Infrastructure.Persistence.Configurations;

using MaintenX.Api.Domain.WorkOrders;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

public sealed class WorkOrderSafetyAcknowledgementConfiguration : IEntityTypeConfiguration<WorkOrderSafetyAcknowledgement>
{
    public void Configure(EntityTypeBuilder<WorkOrderSafetyAcknowledgement> builder)
    {
        builder.ToTable("work_order_safety_acknowledgements", "platform");

        builder.HasKey(e => e.Id).HasName("pk_work_order_safety_acknowledgements");
        builder.Property(e => e.Id).HasColumnName("id").ValueGeneratedNever();

        builder.Property(e => e.TenantId).HasColumnName("tenant_id").IsRequired();
        builder.Property(e => e.WorkOrderId).HasColumnName("work_order_id").IsRequired();
        builder.Property(e => e.TechnicianUserId).HasColumnName("technician_user_id").IsRequired();
        builder.Property(e => e.SafetySnapshotHash).HasColumnName("safety_snapshot_hash").HasMaxLength(64).IsRequired();
        builder.Property(e => e.SafetyGuidelinesSnapshot).HasColumnName("safety_guidelines_snapshot").HasMaxLength(4000).IsRequired();
        builder.Property(e => e.IsConfirmed).HasColumnName("is_confirmed").IsRequired();
        builder.Property(e => e.AcknowledgedAtUtc).HasColumnName("acknowledged_at_utc").HasColumnType("timestamp with time zone").IsRequired();
        builder.Property(e => e.CreatedAtUtc).HasColumnName("created_at_utc").HasColumnType("timestamp with time zone").IsRequired();

        builder.HasIndex(e => new { e.TenantId, e.WorkOrderId, e.TechnicianUserId, e.SafetySnapshotHash })
            .IsUnique()
            .HasDatabaseName("ix_wo_safety_ack_tenant_wo_tech_hash_unique");

        builder.HasOne<WorkOrder>()
            .WithMany()
            .HasForeignKey(e => new { e.TenantId, e.WorkOrderId })
            .HasPrincipalKey(w => new { w.TenantId, w.Id })
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_wo_safety_ack_work_orders_tenant_id_work_order_id");
    }
}

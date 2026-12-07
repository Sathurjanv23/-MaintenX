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
        builder.Property(e => e.Id).ValueGeneratedNever();

        builder.Property(e => e.TenantId).IsRequired();
        builder.Property(e => e.WorkOrderId).IsRequired();
        builder.Property(e => e.TechnicianUserId).IsRequired();
        builder.Property(e => e.SafetySnapshotHash).HasMaxLength(64).IsRequired();
        builder.Property(e => e.SafetyGuidelinesSnapshot).HasMaxLength(4000).IsRequired();
        builder.Property(e => e.IsConfirmed).IsRequired();
        builder.Property(e => e.AcknowledgedAtUtc).IsRequired();
        builder.Property(e => e.CreatedAtUtc).IsRequired();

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

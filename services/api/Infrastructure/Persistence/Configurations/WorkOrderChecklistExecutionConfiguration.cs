namespace MaintenX.Api.Infrastructure.Persistence.Configurations;

using MaintenX.Api.Domain.WorkOrders;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

public sealed class WorkOrderChecklistExecutionConfiguration : IEntityTypeConfiguration<WorkOrderChecklistExecution>
{
    public void Configure(EntityTypeBuilder<WorkOrderChecklistExecution> builder)
    {
        builder.ToTable("work_order_checklist_executions", "platform");

        builder.HasKey(e => e.Id).HasName("pk_work_order_checklist_executions");
        builder.Property(e => e.Id).HasColumnName("id").ValueGeneratedNever();

        builder.Property(e => e.TenantId).HasColumnName("tenant_id").IsRequired();
        builder.Property(e => e.WorkOrderId).HasColumnName("work_order_id").IsRequired();
        builder.Property(e => e.ChecklistItemKey).HasColumnName("checklist_item_key").HasMaxLength(64).IsRequired();
        builder.Property(e => e.SnapshotVersion).HasColumnName("snapshot_version").IsRequired();
        builder.Property(e => e.IsRequiredSnapshot).HasColumnName("is_required_snapshot").IsRequired();
        builder.Property(e => e.IsCompleted).HasColumnName("is_completed").IsRequired();
        builder.Property(e => e.ResponseValue).HasColumnName("response_value").HasMaxLength(2000);
        builder.Property(e => e.CompletedByUserId).HasColumnName("completed_by_user_id");
        builder.Property(e => e.CompletedAtUtc).HasColumnName("completed_at_utc").HasColumnType("timestamp with time zone");
        builder.Property(e => e.CreatedAtUtc).HasColumnName("created_at_utc").HasColumnType("timestamp with time zone").IsRequired();
        builder.Property(e => e.UpdatedAtUtc).HasColumnName("updated_at_utc").HasColumnType("timestamp with time zone").IsRequired();
        builder.Property(e => e.Version).HasColumnName("version").IsConcurrencyToken().IsRequired();

        builder.HasIndex(e => new { e.TenantId, e.WorkOrderId, e.ChecklistItemKey })
            .IsUnique()
            .HasDatabaseName("ix_wo_chk_exec_tenant_wo_item_unique");

        builder.HasOne<WorkOrder>()
            .WithMany()
            .HasForeignKey(e => new { e.TenantId, e.WorkOrderId })
            .HasPrincipalKey(w => new { w.TenantId, w.Id })
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_wo_chk_exec_work_orders_tenant_id_work_order_id");
    }
}

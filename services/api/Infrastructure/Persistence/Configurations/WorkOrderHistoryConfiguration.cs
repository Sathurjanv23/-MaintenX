namespace MaintenX.Api.Infrastructure.Persistence.Configurations;

using MaintenX.Api.Domain.WorkOrders;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

public sealed class WorkOrderHistoryConfiguration : IEntityTypeConfiguration<WorkOrderHistory>
{
    public void Configure(EntityTypeBuilder<WorkOrderHistory> builder)
    {
        builder.ToTable("work_order_histories", "platform", t =>
        {
            t.HasCheckConstraint("ck_work_order_histories_id_non_empty", "id <> '00000000-0000-0000-0000-000000000000'");
            t.HasCheckConstraint("ck_work_order_histories_tenant_id_non_empty", "tenant_id <> '00000000-0000-0000-0000-000000000000'");
            t.HasCheckConstraint("ck_work_order_histories_resulting_version_positive", "resulting_version >= 1");
        });

        builder.HasKey(h => h.Id).HasName("pk_work_order_histories");

        builder.Property(h => h.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(h => h.TenantId).HasColumnName("tenant_id").IsRequired();
        builder.Property(h => h.WorkOrderId).HasColumnName("work_order_id").IsRequired();
        builder.Property(h => h.ActorUserId).HasColumnName("actor_user_id").IsRequired();
        builder.Property(h => h.Action).HasColumnName("action").HasMaxLength(32).HasConversion<string>().IsRequired();
        builder.Property(h => h.PreviousStatus).HasColumnName("previous_status").HasMaxLength(32).HasConversion<string>().IsRequired(false);
        builder.Property(h => h.ResultingStatus).HasColumnName("resulting_status").HasMaxLength(32).HasConversion<string>().IsRequired();
        builder.Property(h => h.PreviousAssigneeUserId).HasColumnName("previous_assignee_user_id").IsRequired(false);
        builder.Property(h => h.ResultingAssigneeUserId).HasColumnName("resulting_assignee_user_id").IsRequired(false);
        builder.Property(h => h.Reason).HasColumnName("reason").HasMaxLength(WorkOrderHistory.MaxReasonLength).IsRequired(false);
        builder.Property(h => h.OccurredAtUtc).HasColumnName("occurred_at_utc").HasColumnType("timestamp with time zone").IsRequired();
        builder.Property(h => h.ResultingVersion).HasColumnName("resulting_version").IsRequired();
        builder.Property(h => h.CorrelationId).HasColumnName("correlation_id").HasMaxLength(WorkOrderHistory.MaxCorrelationIdLength).IsRequired(false);

        builder.HasIndex(h => new { h.TenantId, h.WorkOrderId })
            .HasDatabaseName("ix_work_order_histories_tenant_id_work_order_id");

        builder.HasIndex(h => new { h.TenantId, h.WorkOrderId, h.OccurredAtUtc })
            .HasDatabaseName("ix_work_order_histories_tenant_id_work_order_id_occurred_at_utc");

        builder.HasOne<WorkOrder>()
            .WithMany()
            .HasForeignKey(h => new { h.TenantId, h.WorkOrderId })
            .HasPrincipalKey(w => new { w.TenantId, w.Id })
            .HasConstraintName("fk_work_order_histories_work_orders_tenant_id_work_order_id")
            .OnDelete(DeleteBehavior.Restrict);
    }
}

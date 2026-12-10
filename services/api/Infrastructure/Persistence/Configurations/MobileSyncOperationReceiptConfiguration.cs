namespace MaintenX.Api.Infrastructure.Persistence.Configurations;

using MaintenX.Api.Domain.WorkOrders;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

public sealed class MobileSyncOperationReceiptConfiguration : IEntityTypeConfiguration<MobileSyncOperationReceipt>
{
    public void Configure(EntityTypeBuilder<MobileSyncOperationReceipt> builder)
    {
        builder.ToTable("mobile_sync_operation_receipts", "platform");

        builder.HasKey(e => e.Id).HasName("pk_mobile_sync_operation_receipts");
        builder.Property(e => e.Id).HasColumnName("id").ValueGeneratedNever();

        builder.Property(e => e.TenantId).HasColumnName("tenant_id").IsRequired();
        builder.Property(e => e.ActorUserId).HasColumnName("actor_user_id").IsRequired();
        builder.Property(e => e.WorkOrderId).HasColumnName("work_order_id").IsRequired();
        builder.Property(e => e.IdempotencyKey).HasColumnName("idempotency_key").HasMaxLength(128).IsRequired();
        builder.Property(e => e.OperationType).HasColumnName("operation_type").HasMaxLength(64).IsRequired();
        builder.Property(e => e.PayloadHash).HasColumnName("payload_hash").HasMaxLength(64).IsRequired();
        builder.Property(e => e.HttpStatusCode).HasColumnName("http_status_code").IsRequired();
        builder.Property(e => e.ResponseJson).HasColumnName("response_json").HasMaxLength(8000).IsRequired();
        builder.Property(e => e.ResultingVersion).HasColumnName("resulting_version");
        builder.Property(e => e.ProcessedAtUtc).HasColumnName("processed_at_utc").HasColumnType("timestamp with time zone").IsRequired();
        builder.Property(e => e.CreatedAtUtc).HasColumnName("created_at_utc").HasColumnType("timestamp with time zone").IsRequired();

        builder.HasIndex(e => new { e.TenantId, e.ActorUserId, e.IdempotencyKey })
            .IsUnique()
            .HasDatabaseName("ix_mob_sync_receipt_tenant_actor_idem_unique");

        builder.HasIndex(e => new { e.TenantId, e.WorkOrderId })
            .HasDatabaseName("ix_mobile_sync_operation_receipts_tenant_id_work_order_id");

        builder.HasOne<WorkOrder>()
            .WithMany()
            .HasForeignKey(e => new { e.TenantId, e.WorkOrderId })
            .HasPrincipalKey(w => new { w.TenantId, w.Id })
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_mob_sync_receipt_work_orders_tenant_id_work_order_id");
    }
}

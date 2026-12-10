namespace MaintenX.Api.Infrastructure.Persistence.Configurations;

using MaintenX.Api.Domain.WorkOrders;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

public sealed class WorkOrderAttachmentConfiguration : IEntityTypeConfiguration<WorkOrderAttachment>
{
    public void Configure(EntityTypeBuilder<WorkOrderAttachment> builder)
    {
        builder.ToTable("work_order_attachments", "platform");

        builder.HasKey(e => e.Id).HasName("pk_work_order_attachments");
        builder.Property(e => e.Id).HasColumnName("id").ValueGeneratedNever();

        builder.Property(e => e.TenantId).HasColumnName("tenant_id").IsRequired();
        builder.Property(e => e.WorkOrderId).HasColumnName("work_order_id").IsRequired();
        builder.Property(e => e.SiteId).HasColumnName("site_id").IsRequired();
        builder.Property(e => e.UploadedByUserId).HasColumnName("uploaded_by_user_id").IsRequired();
        builder.Property(e => e.Kind).HasColumnName("kind").HasConversion<string>().HasMaxLength(32).IsRequired();
        builder.Property(e => e.Status).HasColumnName("status").HasConversion<string>().HasMaxLength(32).IsRequired();
        builder.Property(e => e.StorageKey).HasColumnName("storage_key").HasMaxLength(256).IsRequired();
        builder.Property(e => e.FileName).HasColumnName("file_name").HasMaxLength(255).IsRequired();
        builder.Property(e => e.ContentType).HasColumnName("content_type").HasMaxLength(64).IsRequired();
        builder.Property(e => e.DeclaredSizeBytes).HasColumnName("declared_size_bytes").IsRequired();
        builder.Property(e => e.ActualSizeBytes).HasColumnName("actual_size_bytes");
        builder.Property(e => e.DeclaredSha256).HasColumnName("declared_sha256").HasMaxLength(64).IsRequired();
        builder.Property(e => e.VerifiedSha256).HasColumnName("verified_sha256").HasMaxLength(64);
        builder.Property(e => e.UploadExpiresAtUtc).HasColumnName("upload_expires_at_utc").HasColumnType("timestamp with time zone").IsRequired();
        builder.Property(e => e.FinalizedAtUtc).HasColumnName("finalized_at_utc").HasColumnType("timestamp with time zone");
        builder.Property(e => e.RejectionReason).HasColumnName("rejection_reason").HasMaxLength(500);
        builder.Property(e => e.CreatedAtUtc).HasColumnName("created_at_utc").HasColumnType("timestamp with time zone").IsRequired();
        builder.Property(e => e.UpdatedAtUtc).HasColumnName("updated_at_utc").HasColumnType("timestamp with time zone").IsRequired();

        builder.HasIndex(e => e.StorageKey)
            .IsUnique()
            .HasDatabaseName("ix_wo_att_storage_key_unique");

        builder.HasIndex(e => new { e.TenantId, e.WorkOrderId })
            .HasDatabaseName("ix_wo_att_tenant_wo");

        builder.HasOne<WorkOrder>()
            .WithMany()
            .HasForeignKey(e => new { e.TenantId, e.WorkOrderId })
            .HasPrincipalKey(w => new { w.TenantId, w.Id })
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_wo_att_work_orders_tenant_id_work_order_id");
    }
}

namespace MaintenX.Api.Infrastructure.Persistence.Configurations;

using MaintenX.Api.Domain.WorkOrders;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

public sealed class WorkOrderSignOffConfiguration : IEntityTypeConfiguration<WorkOrderSignOff>
{
    public void Configure(EntityTypeBuilder<WorkOrderSignOff> builder)
    {
        builder.ToTable("work_order_sign_offs", "platform");

        builder.HasKey(e => e.Id).HasName("pk_work_order_sign_offs");
        builder.Property(e => e.Id).HasColumnName("id").ValueGeneratedNever();

        builder.Property(e => e.TenantId).HasColumnName("tenant_id").IsRequired();
        builder.Property(e => e.WorkOrderId).HasColumnName("work_order_id").IsRequired();
        builder.Property(e => e.SiteId).HasColumnName("site_id").IsRequired();
        builder.Property(e => e.CapturedByUserId).HasColumnName("captured_by_user_id").IsRequired();
        builder.Property(e => e.SignatureAttachmentId).HasColumnName("signature_attachment_id");
        builder.Property(e => e.SignatoryName).HasColumnName("signatory_name").HasMaxLength(200).IsRequired();
        builder.Property(e => e.SignatoryRole).HasColumnName("signatory_role").HasMaxLength(100).IsRequired();
        builder.Property(e => e.AcknowledgementStatement).HasColumnName("acknowledgement_statement").HasMaxLength(1000).IsRequired();
        builder.Property(e => e.SignatureSha256).HasColumnName("signature_sha256").HasMaxLength(64).IsRequired();
        builder.Property(e => e.CapturedAtUtc).HasColumnName("captured_at_utc").HasColumnType("timestamp with time zone").IsRequired();
        builder.Property(e => e.ServerRecordedAtUtc).HasColumnName("server_recorded_at_utc").HasColumnType("timestamp with time zone").IsRequired();
        builder.Property(e => e.CreatedAtUtc).HasColumnName("created_at_utc").HasColumnType("timestamp with time zone").IsRequired();

        builder.HasIndex(e => new { e.TenantId, e.WorkOrderId })
            .IsUnique()
            .HasDatabaseName("ix_wo_sign_off_tenant_wo_unique");

        builder.HasOne<WorkOrder>()
            .WithMany()
            .HasForeignKey(e => new { e.TenantId, e.WorkOrderId })
            .HasPrincipalKey(w => new { w.TenantId, w.Id })
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_wo_sign_off_work_orders_tenant_id_work_order_id");
    }
}

namespace MaintenX.Api.Infrastructure.Persistence.Configurations;

using MaintenX.Api.Domain.Vendors;
using MaintenX.Api.Domain.WorkOrders;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

public sealed class VendorWorkOrderAssignmentConfiguration : IEntityTypeConfiguration<VendorWorkOrderAssignment>
{
    public void Configure(EntityTypeBuilder<VendorWorkOrderAssignment> builder)
    {
        builder.ToTable("vendor_work_order_assignments", "platform", t =>
        {
            t.HasCheckConstraint("ck_vendor_wo_assign_quote_nonnegative", "quote_amount IS NULL OR quote_amount >= 0");
            t.HasCheckConstraint("ck_vendor_wo_assign_invoice_nonnegative", "invoice_amount IS NULL OR invoice_amount >= 0");
        });

        builder.HasKey(a => a.Id).HasName("pk_vendor_work_order_assignments");
        builder.Property(a => a.Id).HasColumnName("id").ValueGeneratedNever();

        builder.Property(a => a.TenantId).HasColumnName("tenant_id").IsRequired();
        builder.Property(a => a.VendorOrganizationId).HasColumnName("vendor_organization_id").IsRequired();
        builder.Property(a => a.WorkOrderId).HasColumnName("work_order_id").IsRequired();
        builder.Property(a => a.AssignedByUserId).HasColumnName("assigned_by_user_id").IsRequired();
        builder.Property(a => a.Status).HasColumnName("status").HasConversion<string>().HasMaxLength(32).IsRequired();
        builder.Property(a => a.QuoteAmount).HasColumnName("quote_amount").HasPrecision(18, 4);
        builder.Property(a => a.InvoiceReference).HasColumnName("invoice_reference").HasMaxLength(VendorWorkOrderAssignment.MaxInvoiceRefLength);
        builder.Property(a => a.InvoiceAmount).HasColumnName("invoice_amount").HasPrecision(18, 4);
        builder.Property(a => a.VendorNotes).HasColumnName("vendor_notes").HasMaxLength(VendorWorkOrderAssignment.MaxNotesLength);
        builder.Property(a => a.AssignedAtUtc).HasColumnName("assigned_at_utc").HasColumnType("timestamp with time zone").IsRequired();
        builder.Property(a => a.AcknowledgedAtUtc).HasColumnName("acknowledged_at_utc").HasColumnType("timestamp with time zone");
        builder.Property(a => a.CompletedAtUtc).HasColumnName("completed_at_utc").HasColumnType("timestamp with time zone");
        builder.Property(a => a.RevokedAtUtc).HasColumnName("revoked_at_utc").HasColumnType("timestamp with time zone");
        builder.Property(a => a.UpdatedAtUtc).HasColumnName("updated_at_utc").HasColumnType("timestamp with time zone").IsRequired();
        builder.Property(a => a.Version).HasColumnName("version").IsConcurrencyToken().IsRequired();

        builder.HasIndex(a => new { a.TenantId, a.VendorOrganizationId, a.WorkOrderId })
            .HasDatabaseName("ix_vendor_wo_assign_tenant_vendor_wo");

        builder.HasIndex(a => new { a.TenantId, a.WorkOrderId })
            .HasDatabaseName("ix_vendor_wo_assign_tenant_wo");

        builder.HasOne<VendorOrganization>()
            .WithMany()
            .HasForeignKey(a => new { a.TenantId, a.VendorOrganizationId })
            .HasPrincipalKey(v => new { v.TenantId, v.Id })
            .HasConstraintName("fk_vendor_wo_assign_vendor")
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<WorkOrder>()
            .WithMany()
            .HasForeignKey(a => new { a.TenantId, a.WorkOrderId })
            .HasPrincipalKey(w => new { w.TenantId, w.Id })
            .HasConstraintName("fk_vendor_wo_assign_work_order")
            .OnDelete(DeleteBehavior.Restrict);
    }
}

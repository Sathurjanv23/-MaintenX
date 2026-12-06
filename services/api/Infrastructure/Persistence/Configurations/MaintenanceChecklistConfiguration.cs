namespace MaintenX.Api.Infrastructure.Persistence.Configurations;

using MaintenX.Api.Domain.MaintenanceSchedules;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

public sealed class MaintenanceChecklistConfiguration : IEntityTypeConfiguration<MaintenanceChecklist>
{
    public void Configure(EntityTypeBuilder<MaintenanceChecklist> builder)
    {
        builder.ToTable("maintenance_checklists", "platform", t =>
        {
            t.HasCheckConstraint("ck_maintenance_checklists_id_non_empty", "id <> '00000000-0000-0000-0000-000000000000'");
            t.HasCheckConstraint("ck_maintenance_checklists_tenant_id_non_empty", "tenant_id <> '00000000-0000-0000-0000-000000000000'");
            t.HasCheckConstraint("ck_maintenance_checklists_version_positive", "version >= 1");
        });

        builder.HasKey(c => c.Id).HasName("pk_maintenance_checklists");
        builder.HasAlternateKey(c => new { c.TenantId, c.Id }).HasName("ak_maintenance_checklists_tenant_id_id");

        builder.Property(c => c.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(c => c.TenantId).HasColumnName("tenant_id").IsRequired();
        builder.Property(c => c.Name).HasColumnName("name").HasMaxLength(MaintenanceChecklist.MaxNameLength).IsRequired();
        builder.Property(c => c.Description).HasColumnName("description").HasMaxLength(MaintenanceChecklist.MaxDescriptionLength).IsRequired(false);
        builder.Property(c => c.SafetyGuidelines).HasColumnName("safety_guidelines").HasMaxLength(MaintenanceChecklist.MaxSafetyGuidelinesLength).IsRequired(false);
        builder.Property(c => c.IsArchived).HasColumnName("is_archived").IsRequired();
        builder.Property(c => c.ArchivedAtUtc).HasColumnName("archived_at_utc").HasColumnType("timestamp with time zone").IsRequired(false);
        builder.Property(c => c.CreatedAtUtc).HasColumnName("created_at_utc").HasColumnType("timestamp with time zone").IsRequired();
        builder.Property(c => c.UpdatedAtUtc).HasColumnName("updated_at_utc").HasColumnType("timestamp with time zone").IsRequired();
        builder.Property(c => c.Version).HasColumnName("version").IsConcurrencyToken().IsRequired();

        builder.Navigation(c => c.Items).UsePropertyAccessMode(PropertyAccessMode.Field);

        builder.HasIndex(c => new { c.TenantId, c.IsArchived, c.Name })
            .HasDatabaseName("ix_maintenance_checklists_tenant_id_is_archived_name");
    }
}

public sealed class MaintenanceChecklistItemConfiguration : IEntityTypeConfiguration<MaintenanceChecklistItem>
{
    public void Configure(EntityTypeBuilder<MaintenanceChecklistItem> builder)
    {
        builder.ToTable("maintenance_checklist_items", "platform", t =>
        {
            t.HasCheckConstraint("ck_maintenance_checklist_items_id_non_empty", "id <> '00000000-0000-0000-0000-000000000000'");
            t.HasCheckConstraint("ck_maintenance_checklist_items_tenant_id_non_empty", "tenant_id <> '00000000-0000-0000-0000-000000000000'");
            t.HasCheckConstraint("ck_maintenance_checklist_items_sort_order_positive", "sort_order >= 1");
        });

        builder.HasKey(i => i.Id).HasName("pk_maintenance_checklist_items");

        builder.Property(i => i.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(i => i.TenantId).HasColumnName("tenant_id").IsRequired();
        builder.Property(i => i.ChecklistId).HasColumnName("checklist_id").IsRequired();
        builder.Property(i => i.SortOrder).HasColumnName("sort_order").IsRequired();
        builder.Property(i => i.Title).HasColumnName("title").HasMaxLength(MaintenanceChecklistItem.MaxTitleLength).IsRequired();
        builder.Property(i => i.Instructions).HasColumnName("instructions").HasMaxLength(MaintenanceChecklistItem.MaxInstructionsLength).IsRequired(false);
        builder.Property(i => i.IsRequired).HasColumnName("is_required").IsRequired();

        builder.HasIndex(i => new { i.TenantId, i.ChecklistId })
            .HasDatabaseName("ix_maintenance_checklist_items_tenant_id_checklist_id");

        builder.HasOne<MaintenanceChecklist>()
            .WithMany(c => c.Items)
            .HasForeignKey(i => new { i.TenantId, i.ChecklistId })
            .HasPrincipalKey(c => new { c.TenantId, c.Id })
            .HasConstraintName("fk_maintenance_checklist_items_checklists_tenant_id_checklist_id")
            .OnDelete(DeleteBehavior.Cascade);
    }
}

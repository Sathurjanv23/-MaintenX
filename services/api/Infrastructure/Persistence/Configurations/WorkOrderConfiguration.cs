namespace MaintenX.Api.Infrastructure.Persistence.Configurations;

using MaintenX.Api.Domain.Assets;
using MaintenX.Api.Domain.Facilities;
using MaintenX.Api.Domain.MaintenanceSchedules;
using MaintenX.Api.Domain.WorkOrders;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

public sealed class WorkOrderConfiguration : IEntityTypeConfiguration<WorkOrder>
{
    public void Configure(EntityTypeBuilder<WorkOrder> builder)
    {
        builder.ToTable("work_orders", "platform", t =>
        {
            t.HasCheckConstraint("ck_work_orders_id_non_empty", "id <> '00000000-0000-0000-0000-000000000000'");
            t.HasCheckConstraint("ck_work_orders_tenant_id_non_empty", "tenant_id <> '00000000-0000-0000-0000-000000000000'");
            t.HasCheckConstraint("ck_work_orders_category", "category IN ('Electrical', 'Plumbing', 'Hvac', 'Mechanical', 'Structural', 'Safety', 'Cleaning', 'General')");
            t.HasCheckConstraint("ck_work_orders_priority", "priority IN ('Low', 'Medium', 'High', 'Emergency')");
            t.HasCheckConstraint("ck_work_orders_status", "status IN ('Open', 'Triaged', 'Assigned', 'InProgress', 'OnHold', 'PendingVerification', 'Closed', 'Reopened', 'Cancelled')");
            t.HasCheckConstraint("ck_work_orders_version_positive", "version >= 1");
            t.HasCheckConstraint("ck_work_orders_labor_minutes_non_negative", "labor_minutes >= 0");
            t.HasCheckConstraint("ck_work_orders_labor_cost_non_negative", "labor_cost >= 0");
            t.HasCheckConstraint("ck_work_orders_parts_cost_non_negative", "parts_cost >= 0");
            t.HasCheckConstraint("ck_work_orders_hierarchy_consistency", "(floor_id IS NULL OR building_id IS NOT NULL) AND (facility_unit_id IS NULL OR (floor_id IS NOT NULL AND building_id IS NOT NULL))");
        });

        builder.HasKey(w => w.Id).HasName("pk_work_orders");
        builder.HasAlternateKey(w => new { w.TenantId, w.Id }).HasName("ak_work_orders_tenant_id_id");

        builder.Property(w => w.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(w => w.TenantId).HasColumnName("tenant_id").IsRequired();
        builder.Property(w => w.ReferenceNumber).HasColumnName("reference_number").HasMaxLength(WorkOrder.MaxReferenceLength).IsRequired();
        builder.Property(w => w.Title).HasColumnName("title").HasMaxLength(WorkOrder.MaxTitleLength).IsRequired();
        builder.Property(w => w.Description).HasColumnName("description").HasMaxLength(WorkOrder.MaxDescriptionLength).IsRequired();
        builder.Property(w => w.Category).HasColumnName("category").HasMaxLength(32).HasConversion<string>().IsRequired();
        builder.Property(w => w.Priority).HasColumnName("priority").HasMaxLength(32).HasConversion<string>().IsRequired();
        builder.Property(w => w.Status).HasColumnName("status").HasMaxLength(32).HasConversion<string>().IsRequired();

        builder.Property(w => w.RequesterUserId).HasColumnName("requester_user_id").IsRequired();
        builder.Property(w => w.AssignedToUserId).HasColumnName("assigned_to_user_id").IsRequired(false);

        builder.Property(w => w.SiteId).HasColumnName("site_id").IsRequired();
        builder.Property(w => w.BuildingId).HasColumnName("building_id").IsRequired(false);
        builder.Property(w => w.FloorId).HasColumnName("floor_id").IsRequired(false);
        builder.Property(w => w.FacilityUnitId).HasColumnName("facility_unit_id").IsRequired(false);
        builder.Property(w => w.AssetId).HasColumnName("asset_id").IsRequired(false);

        builder.Property(w => w.IdempotencyKey).HasColumnName("idempotency_key").HasMaxLength(WorkOrder.MaxIdempotencyKeyLength).IsRequired(false);

        builder.Property(w => w.ReportedAtUtc).HasColumnName("reported_at_utc").HasColumnType("timestamp with time zone").IsRequired();
        builder.Property(w => w.TriagedAtUtc).HasColumnName("triaged_at_utc").HasColumnType("timestamp with time zone").IsRequired(false);
        builder.Property(w => w.AssignedAtUtc).HasColumnName("assigned_at_utc").HasColumnType("timestamp with time zone").IsRequired(false);
        builder.Property(w => w.ScheduledStartAtUtc).HasColumnName("scheduled_start_at_utc").HasColumnType("timestamp with time zone").IsRequired(false);
        builder.Property(w => w.ScheduledDueAtUtc).HasColumnName("scheduled_due_at_utc").HasColumnType("timestamp with time zone").IsRequired(false);
        builder.Property(w => w.ActualStartedAtUtc).HasColumnName("actual_started_at_utc").HasColumnType("timestamp with time zone").IsRequired(false);
        builder.Property(w => w.CompletedAtUtc).HasColumnName("completed_at_utc").HasColumnType("timestamp with time zone").IsRequired(false);
        builder.Property(w => w.VerifiedAtUtc).HasColumnName("verified_at_utc").HasColumnType("timestamp with time zone").IsRequired(false);
        builder.Property(w => w.VerifiedByUserId).HasColumnName("verified_by_user_id").IsRequired(false);
        builder.Property(w => w.ClosedAtUtc).HasColumnName("closed_at_utc").HasColumnType("timestamp with time zone").IsRequired(false);
        builder.Property(w => w.CancelledAtUtc).HasColumnName("cancelled_at_utc").HasColumnType("timestamp with time zone").IsRequired(false);

        builder.Property(w => w.ResolutionSummary).HasColumnName("resolution_summary").HasMaxLength(WorkOrder.MaxSummaryLength).IsRequired(false);
        builder.Property(w => w.VerificationNotes).HasColumnName("verification_notes").HasMaxLength(WorkOrder.MaxSummaryLength).IsRequired(false);
        builder.Property(w => w.CancellationReason).HasColumnName("cancellation_reason").HasMaxLength(WorkOrder.MaxReasonLength).IsRequired(false);
        builder.Property(w => w.HoldReason).HasColumnName("hold_reason").HasMaxLength(WorkOrder.MaxReasonLength).IsRequired(false);
        builder.Property(w => w.ReopenReason).HasColumnName("reopen_reason").HasMaxLength(WorkOrder.MaxReasonLength).IsRequired(false);

        builder.Property(w => w.LaborMinutes).HasColumnName("labor_minutes").IsRequired();
        builder.Property(w => w.LaborCost).HasColumnName("labor_cost").HasColumnType("numeric(18,2)").IsRequired();
        builder.Property(w => w.PartsCost).HasColumnName("parts_cost").HasColumnType("numeric(18,2)").IsRequired();

        builder.Property(w => w.MaintenanceScheduleId).HasColumnName("maintenance_schedule_id").IsRequired(false);
        builder.Property(w => w.MaintenanceScheduleOccurrenceId).HasColumnName("maintenance_schedule_occurrence_id").IsRequired(false);
        builder.Property(w => w.AssignedTeamId).HasColumnName("assigned_team_id").IsRequired(false);
        builder.Property(w => w.SafetyGuidelines).HasColumnName("safety_guidelines").HasMaxLength(MaintenanceSchedule.MaxSafetyGuidelinesLength).IsRequired(false);
        builder.Property(w => w.ChecklistSnapshotJson).HasColumnName("checklist_snapshot_json").HasColumnType("text").IsRequired(false);

        builder.Property(w => w.CreatedAtUtc).HasColumnName("created_at_utc").HasColumnType("timestamp with time zone").IsRequired();
        builder.Property(w => w.UpdatedAtUtc).HasColumnName("updated_at_utc").HasColumnType("timestamp with time zone").IsRequired();
        builder.Property(w => w.Version).HasColumnName("version").IsConcurrencyToken().IsRequired();

        builder.HasIndex(w => new { w.TenantId, w.ReferenceNumber })
            .IsUnique()
            .HasDatabaseName("ix_work_orders_tenant_id_reference_number");

        builder.HasIndex(w => new { w.TenantId, w.IdempotencyKey })
            .IsUnique()
            .HasFilter("idempotency_key IS NOT NULL")
            .HasDatabaseName("ix_work_orders_tenant_id_idempotency_key");

        builder.HasIndex(w => new { w.TenantId, w.Status })
            .HasDatabaseName("ix_work_orders_tenant_id_status");

        builder.HasIndex(w => new { w.TenantId, w.Priority })
            .HasDatabaseName("ix_work_orders_tenant_id_priority");

        builder.HasIndex(w => new { w.TenantId, w.AssignedToUserId, w.Status })
            .HasDatabaseName("ix_work_orders_tenant_id_assigned_to_user_id_status");

        builder.HasIndex(w => new { w.TenantId, w.RequesterUserId, w.Status })
            .HasDatabaseName("ix_work_orders_tenant_id_requester_user_id_status");

        builder.HasIndex(w => new { w.TenantId, w.SiteId })
            .HasDatabaseName("ix_work_orders_tenant_id_site_id");

        builder.HasIndex(w => new { w.TenantId, w.SiteId, w.BuildingId })
            .HasDatabaseName("ix_work_orders_tenant_id_site_id_building_id");

        builder.HasIndex(w => new { w.TenantId, w.SiteId, w.BuildingId, w.FloorId })
            .HasDatabaseName("ix_work_orders_tenant_id_site_id_building_id_floor_id");

        builder.HasIndex(w => new { w.TenantId, w.SiteId, w.BuildingId, w.FloorId, w.FacilityUnitId })
            .HasDatabaseName("ix_work_orders_tenant_id_site_id_building_id_floor_id_facility_unit_id");

        builder.HasIndex(w => new { w.TenantId, w.AssetId })
            .HasDatabaseName("ix_work_orders_tenant_id_asset_id");

        builder.HasIndex(w => new { w.TenantId, w.MaintenanceScheduleId })
            .HasDatabaseName("ix_work_orders_tenant_id_maintenance_schedule_id");

        builder.HasIndex(w => new { w.TenantId, w.MaintenanceScheduleOccurrenceId })
            .IsUnique()
            .HasFilter("maintenance_schedule_occurrence_id IS NOT NULL")
            .HasDatabaseName("ix_work_orders_tenant_id_maintenance_schedule_occurrence_id");

        builder.HasIndex(w => new { w.TenantId, w.AssignedTeamId })
            .HasDatabaseName("ix_work_orders_tenant_id_assigned_team_id");

        builder.HasOne<Site>()
            .WithMany()
            .HasForeignKey(w => new { w.TenantId, w.SiteId })
            .HasPrincipalKey(s => new { s.TenantId, s.Id })
            .HasConstraintName("fk_work_orders_sites_tenant_id_site_id")
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<Building>()
            .WithMany()
            .HasForeignKey(w => new { w.TenantId, w.SiteId, w.BuildingId })
            .HasPrincipalKey(b => new { b.TenantId, b.SiteId, b.Id })
            .HasConstraintName("fk_work_orders_buildings_tenant_id_site_id_building_id")
            .IsRequired(false)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<Floor>()
            .WithMany()
            .HasForeignKey(w => new { w.TenantId, w.SiteId, w.BuildingId, w.FloorId })
            .HasPrincipalKey(f => new { f.TenantId, f.SiteId, f.BuildingId, f.Id })
            .HasConstraintName("fk_work_orders_floors_tenant_id_site_id_building_id_floor_id")
            .IsRequired(false)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<FacilityUnit>()
            .WithMany()
            .HasForeignKey(w => new { w.TenantId, w.SiteId, w.BuildingId, w.FloorId, w.FacilityUnitId })
            .HasPrincipalKey(u => new { u.TenantId, u.SiteId, u.BuildingId, u.FloorId, u.Id })
            .HasConstraintName("fk_work_orders_facility_units_tenant_id_site_id_building_id_floor_id_facility_unit_id")
            .IsRequired(false)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<Asset>()
            .WithMany()
            .HasForeignKey(w => new { w.TenantId, w.AssetId })
            .HasPrincipalKey(a => new { a.TenantId, a.Id })
            .HasConstraintName("fk_work_orders_assets_tenant_id_asset_id")
            .IsRequired(false)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<MaintenanceSchedule>()
            .WithMany()
            .HasForeignKey(w => new { w.TenantId, w.MaintenanceScheduleId })
            .HasPrincipalKey(s => new { s.TenantId, s.Id })
            .HasConstraintName("fk_work_orders_maintenance_schedules_tenant_id_maintenance_schedule_id")
            .IsRequired(false)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<MaintenanceScheduleOccurrence>()
            .WithMany()
            .HasForeignKey(w => new { w.TenantId, w.MaintenanceScheduleOccurrenceId })
            .HasPrincipalKey(o => new { o.TenantId, o.Id })
            .HasConstraintName("fk_work_orders_occurrences_tenant_id_occurrence_id")
            .IsRequired(false)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<TechnicianTeam>()
            .WithMany()
            .HasForeignKey(w => new { w.TenantId, w.AssignedTeamId })
            .HasPrincipalKey(t => new { t.TenantId, t.Id })
            .HasConstraintName("fk_work_orders_technician_teams_tenant_id_assigned_team_id")
            .IsRequired(false)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

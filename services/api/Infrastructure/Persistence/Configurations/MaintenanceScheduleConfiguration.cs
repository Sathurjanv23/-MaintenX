namespace MaintenX.Api.Infrastructure.Persistence.Configurations;

using MaintenX.Api.Domain.Assets;
using MaintenX.Api.Domain.Facilities;
using MaintenX.Api.Domain.MaintenanceSchedules;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

public sealed class MaintenanceScheduleConfiguration : IEntityTypeConfiguration<MaintenanceSchedule>
{
    public void Configure(EntityTypeBuilder<MaintenanceSchedule> builder)
    {
        builder.ToTable("maintenance_schedules", "platform", t =>
        {
            t.HasCheckConstraint("ck_maintenance_schedules_id_non_empty", "id <> '00000000-0000-0000-0000-000000000000'");
            t.HasCheckConstraint("ck_maintenance_schedules_tenant_id_non_empty", "tenant_id <> '00000000-0000-0000-0000-000000000000'");
            t.HasCheckConstraint("ck_maintenance_schedules_status", "status IN ('Draft', 'Active', 'Paused', 'Archived')");
            t.HasCheckConstraint("ck_maintenance_schedules_recurrence_type", "recurrence_type IN ('Calendar', 'Runtime')");
            t.HasCheckConstraint("ck_maintenance_schedules_category", "work_order_category IN ('Electrical', 'Plumbing', 'Hvac', 'Mechanical', 'Structural', 'Safety', 'Cleaning', 'General')");
            t.HasCheckConstraint("ck_maintenance_schedules_priority", "work_order_priority IN ('Low', 'Medium', 'High', 'Emergency')");
            t.HasCheckConstraint("ck_maintenance_schedules_version_positive", "version >= 1");
            t.HasCheckConstraint("ck_maintenance_schedules_lead_time_range", "lead_time_days >= 0 AND lead_time_days <= 90");
            t.HasCheckConstraint("ck_maintenance_schedules_hierarchy_consistency", "(floor_id IS NULL OR building_id IS NOT NULL) AND (facility_unit_id IS NULL OR (floor_id IS NOT NULL AND building_id IS NOT NULL))");
        });

        builder.HasKey(s => s.Id).HasName("pk_maintenance_schedules");
        builder.HasAlternateKey(s => new { s.TenantId, s.Id }).HasName("ak_maintenance_schedules_tenant_id_id");

        builder.Property(s => s.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(s => s.TenantId).HasColumnName("tenant_id").IsRequired();
        builder.Property(s => s.Code).HasColumnName("code").HasMaxLength(MaintenanceSchedule.MaxCodeLength).IsRequired();
        builder.Property(s => s.Title).HasColumnName("title").HasMaxLength(MaintenanceSchedule.MaxTitleLength).IsRequired();
        builder.Property(s => s.Description).HasColumnName("description").HasMaxLength(MaintenanceSchedule.MaxDescriptionLength).IsRequired();
        builder.Property(s => s.SafetyGuidelines).HasColumnName("safety_guidelines").HasMaxLength(MaintenanceSchedule.MaxSafetyGuidelinesLength).IsRequired(false);

        builder.Property(s => s.Status).HasColumnName("status").HasMaxLength(32).HasConversion<string>().IsRequired();
        builder.Property(s => s.RecurrenceType).HasColumnName("recurrence_type").HasMaxLength(32).HasConversion<string>().IsRequired();

        builder.Property(s => s.WorkOrderCategory).HasColumnName("work_order_category").HasMaxLength(32).HasConversion<string>().IsRequired();
        builder.Property(s => s.WorkOrderPriority).HasColumnName("work_order_priority").HasMaxLength(32).HasConversion<string>().IsRequired();
        builder.Property(s => s.EstimatedDurationMinutes).HasColumnName("estimated_duration_minutes").IsRequired(false);
        builder.Property(s => s.LeadTimeDays).HasColumnName("lead_time_days").IsRequired();

        builder.Property(s => s.SiteId).HasColumnName("site_id").IsRequired();
        builder.Property(s => s.BuildingId).HasColumnName("building_id").IsRequired(false);
        builder.Property(s => s.FloorId).HasColumnName("floor_id").IsRequired(false);
        builder.Property(s => s.FacilityUnitId).HasColumnName("facility_unit_id").IsRequired(false);
        builder.Property(s => s.AssetId).HasColumnName("asset_id").IsRequired(false);

        builder.Property(s => s.ChecklistId).HasColumnName("checklist_id").IsRequired(false);
        builder.Property(s => s.DefaultTechnicianTeamId).HasColumnName("default_technician_team_id").IsRequired(false);
        builder.Property(s => s.DefaultAssignedToUserId).HasColumnName("default_assigned_to_user_id").IsRequired(false);

        builder.Property(s => s.CalendarFrequency).HasColumnName("calendar_frequency").HasMaxLength(32).HasConversion<string>().IsRequired(false);
        builder.Property(s => s.CalendarInterval).HasColumnName("calendar_interval").IsRequired(false);
        builder.Property(s => s.CalendarDaysOfWeekMask).HasColumnName("calendar_days_of_week_mask").IsRequired(false);
        builder.Property(s => s.CalendarDayOfMonth).HasColumnName("calendar_day_of_month").IsRequired(false);
        builder.Property(s => s.CalendarMonthOfYear).HasColumnName("calendar_month_of_year").IsRequired(false);
        builder.Property(s => s.CalendarTimeOfDayMinutes).HasColumnName("calendar_time_of_day_minutes").IsRequired(false);
        builder.Property(s => s.CalendarTimeZoneId).HasColumnName("calendar_time_zone_id").HasMaxLength(CalendarRecurrenceRule.MaxTimeZoneIdLength).IsRequired(false);
        builder.Property(s => s.CalendarMaxCatchUpOccurrences).HasColumnName("calendar_max_catch_up_occurrences").IsRequired(false);

        builder.Property(s => s.RuntimeMeterUnit).HasColumnName("runtime_meter_unit").HasMaxLength(32).HasConversion<string>().IsRequired(false);
        builder.Property(s => s.RuntimeThresholdInterval).HasColumnName("runtime_threshold_interval").HasColumnType("numeric(18,4)").IsRequired(false);
        builder.Property(s => s.RuntimeStartingBaselineReading).HasColumnName("runtime_starting_baseline_reading").HasColumnType("numeric(18,4)").IsRequired(false);
        builder.Property(s => s.RuntimeMaxOccurrencesPerBatch).HasColumnName("runtime_max_occurrences_per_batch").IsRequired(false);

        builder.Property(s => s.StartAtUtc).HasColumnName("start_at_utc").HasColumnType("timestamp with time zone").IsRequired();
        builder.Property(s => s.EndAtUtc).HasColumnName("end_at_utc").HasColumnType("timestamp with time zone").IsRequired(false);
        builder.Property(s => s.NextDueAtUtc).HasColumnName("next_due_at_utc").HasColumnType("timestamp with time zone").IsRequired(false);
        builder.Property(s => s.LastGeneratedAtUtc).HasColumnName("last_generated_at_utc").HasColumnType("timestamp with time zone").IsRequired(false);
        builder.Property(s => s.LastOccurrenceSequence).HasColumnName("last_occurrence_sequence").IsRequired();

        builder.Property(s => s.NextRuntimeThreshold).HasColumnName("next_runtime_threshold").HasColumnType("numeric(18,4)").IsRequired(false);
        builder.Property(s => s.RuntimeEpoch).HasColumnName("runtime_epoch").IsRequired();

        builder.Property(s => s.PausedAtUtc).HasColumnName("paused_at_utc").HasColumnType("timestamp with time zone").IsRequired(false);
        builder.Property(s => s.ArchivedAtUtc).HasColumnName("archived_at_utc").HasColumnType("timestamp with time zone").IsRequired(false);
        builder.Property(s => s.LastFailureAtUtc).HasColumnName("last_failure_at_utc").HasColumnType("timestamp with time zone").IsRequired(false);
        builder.Property(s => s.ConsecutiveFailureCount).HasColumnName("consecutive_failure_count").IsRequired();
        builder.Property(s => s.LastFailureReason).HasColumnName("last_failure_reason").HasMaxLength(MaintenanceSchedule.MaxFailureReasonLength).IsRequired(false);

        builder.Property(s => s.CreatedByUserId).HasColumnName("created_by_user_id").IsRequired();
        builder.Property(s => s.CreatedAtUtc).HasColumnName("created_at_utc").HasColumnType("timestamp with time zone").IsRequired();
        builder.Property(s => s.UpdatedAtUtc).HasColumnName("updated_at_utc").HasColumnType("timestamp with time zone").IsRequired();
        builder.Property(s => s.Version).HasColumnName("version").IsConcurrencyToken().IsRequired();

        builder.HasIndex(s => new { s.TenantId, s.Code })
            .IsUnique()
            .HasDatabaseName("ix_maintenance_schedules_tenant_id_code");

        builder.HasIndex(s => new { s.Status, s.RecurrenceType, s.NextDueAtUtc })
            .HasDatabaseName("ix_maintenance_schedules_due_polling");

        builder.HasIndex(s => new { s.TenantId, s.AssetId, s.Status, s.RecurrenceType })
            .HasDatabaseName("ix_maintenance_schedules_tenant_id_asset_id_status_recurrence_type");

        builder.HasIndex(s => new { s.TenantId, s.SiteId })
            .HasDatabaseName("ix_maintenance_schedules_tenant_id_site_id");

        builder.HasIndex(s => new { s.TenantId, s.SiteId, s.BuildingId })
            .HasDatabaseName("ix_maintenance_schedules_tenant_id_site_id_building_id");

        builder.HasIndex(s => new { s.TenantId, s.SiteId, s.BuildingId, s.FloorId })
            .HasDatabaseName("ix_maintenance_schedules_tenant_id_site_id_building_id_floor_id");

        builder.HasIndex(s => new { s.TenantId, s.SiteId, s.BuildingId, s.FloorId, s.FacilityUnitId })
            .HasDatabaseName("ix_maintenance_schedules_tenant_id_site_id_building_id_floor_id_facility_unit_id");

        builder.HasIndex(s => new { s.TenantId, s.AssetId })
            .HasDatabaseName("ix_maintenance_schedules_tenant_id_asset_id");

        builder.HasIndex(s => new { s.TenantId, s.ChecklistId })
            .HasDatabaseName("ix_maintenance_schedules_tenant_id_checklist_id");

        builder.HasIndex(s => new { s.TenantId, s.DefaultTechnicianTeamId })
            .HasDatabaseName("ix_maintenance_schedules_tenant_id_default_technician_team_id");

        builder.HasOne<Site>()
            .WithMany()
            .HasForeignKey(s => new { s.TenantId, s.SiteId })
            .HasPrincipalKey(site => new { site.TenantId, site.Id })
            .HasConstraintName("fk_maintenance_schedules_sites_tenant_id_site_id")
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<Building>()
            .WithMany()
            .HasForeignKey(s => new { s.TenantId, s.SiteId, s.BuildingId })
            .HasPrincipalKey(b => new { b.TenantId, b.SiteId, b.Id })
            .HasConstraintName("fk_maintenance_schedules_buildings_tenant_id_site_id_building_id")
            .IsRequired(false)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<Floor>()
            .WithMany()
            .HasForeignKey(s => new { s.TenantId, s.SiteId, s.BuildingId, s.FloorId })
            .HasPrincipalKey(f => new { f.TenantId, f.SiteId, f.BuildingId, f.Id })
            .HasConstraintName("fk_maintenance_schedules_floors_tenant_id_site_id_building_id_floor_id")
            .IsRequired(false)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<FacilityUnit>()
            .WithMany()
            .HasForeignKey(s => new { s.TenantId, s.SiteId, s.BuildingId, s.FloorId, s.FacilityUnitId })
            .HasPrincipalKey(u => new { u.TenantId, u.SiteId, u.BuildingId, u.FloorId, u.Id })
            .HasConstraintName("fk_maintenance_schedules_facility_units_tenant_id_site_id_building_id_floor_id_facility_unit_id")
            .IsRequired(false)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<Asset>()
            .WithMany()
            .HasForeignKey(s => new { s.TenantId, s.AssetId })
            .HasPrincipalKey(a => new { a.TenantId, a.Id })
            .HasConstraintName("fk_maintenance_schedules_assets_tenant_id_asset_id")
            .IsRequired(false)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<MaintenanceChecklist>()
            .WithMany()
            .HasForeignKey(s => new { s.TenantId, s.ChecklistId })
            .HasPrincipalKey(c => new { c.TenantId, c.Id })
            .HasConstraintName("fk_maintenance_schedules_checklists_tenant_id_checklist_id")
            .IsRequired(false)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<TechnicianTeam>()
            .WithMany()
            .HasForeignKey(s => new { s.TenantId, s.DefaultTechnicianTeamId })
            .HasPrincipalKey(team => new { team.TenantId, team.Id })
            .HasConstraintName("fk_maintenance_schedules_teams_tenant_id_default_technician_team_id")
            .IsRequired(false)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class MaintenanceScheduleOccurrenceConfiguration : IEntityTypeConfiguration<MaintenanceScheduleOccurrence>
{
    public void Configure(EntityTypeBuilder<MaintenanceScheduleOccurrence> builder)
    {
        builder.ToTable("maintenance_schedule_occurrences", "platform", t =>
        {
            t.HasCheckConstraint("ck_maintenance_schedule_occurrences_id_non_empty", "id <> '00000000-0000-0000-0000-000000000000'");
            t.HasCheckConstraint("ck_maintenance_schedule_occurrences_tenant_id_non_empty", "tenant_id <> '00000000-0000-0000-0000-000000000000'");
            t.HasCheckConstraint("ck_maintenance_schedule_occurrences_status", "status IN ('Pending', 'Generated', 'Skipped', 'Failed')");
            t.HasCheckConstraint("ck_maintenance_schedule_occurrences_seq_positive", "sequence_number >= 1");
        });

        builder.HasKey(o => o.Id).HasName("pk_maintenance_schedule_occurrences");
        builder.HasAlternateKey(o => new { o.TenantId, o.Id }).HasName("ak_maintenance_schedule_occurrences_tenant_id_id");

        builder.Property(o => o.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(o => o.TenantId).HasColumnName("tenant_id").IsRequired();
        builder.Property(o => o.ScheduleId).HasColumnName("schedule_id").IsRequired();
        builder.Property(o => o.OccurrenceKey).HasColumnName("occurrence_key").HasMaxLength(MaintenanceScheduleOccurrence.MaxOccurrenceKeyLength).IsRequired();
        builder.Property(o => o.SequenceNumber).HasColumnName("sequence_number").IsRequired();
        builder.Property(o => o.ScheduledDueAtUtc).HasColumnName("scheduled_due_at_utc").HasColumnType("timestamp with time zone").IsRequired();
        builder.Property(o => o.TriggerMeterValue).HasColumnName("trigger_meter_value").HasColumnType("numeric(18,4)").IsRequired(false);
        builder.Property(o => o.Status).HasColumnName("status").HasMaxLength(32).HasConversion<string>().IsRequired();
        builder.Property(o => o.GeneratedWorkOrderId).HasColumnName("generated_work_order_id").IsRequired(false);
        builder.Property(o => o.FailureReason).HasColumnName("failure_reason").HasMaxLength(MaintenanceScheduleOccurrence.MaxReasonLength).IsRequired(false);
        builder.Property(o => o.CreatedAtUtc).HasColumnName("created_at_utc").HasColumnType("timestamp with time zone").IsRequired();
        builder.Property(o => o.ProcessedAtUtc).HasColumnName("processed_at_utc").HasColumnType("timestamp with time zone").IsRequired(false);

        builder.HasIndex(o => new { o.TenantId, o.ScheduleId })
            .HasDatabaseName("ix_maintenance_schedule_occurrences_tenant_id_schedule_id");

        builder.HasIndex(o => new { o.TenantId, o.ScheduleId, o.OccurrenceKey })
            .IsUnique()
            .HasDatabaseName("ix_maintenance_schedule_occurrences_unique_key");

        builder.HasOne<MaintenanceSchedule>()
            .WithMany()
            .HasForeignKey(o => new { o.TenantId, o.ScheduleId })
            .HasPrincipalKey(s => new { s.TenantId, s.Id })
            .HasConstraintName("fk_maintenance_schedule_occurrences_schedules_tenant_id_schedule_id")
            .OnDelete(DeleteBehavior.Cascade);
    }
}

using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MaintenX.Api.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddPreventiveMaintenance : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "maintenance_checklists",
                schema: "platform",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    description = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    safety_guidelines = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true),
                    is_archived = table.Column<bool>(type: "boolean", nullable: false),
                    archived_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    created_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    updated_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    version = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_maintenance_checklists", x => x.id);
                    table.UniqueConstraint("ak_maintenance_checklists_tenant_id_id", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_maintenance_checklists_id_non_empty", "id <> '00000000-0000-0000-0000-000000000000'");
                    table.CheckConstraint("ck_maintenance_checklists_tenant_id_non_empty", "tenant_id <> '00000000-0000-0000-0000-000000000000'");
                    table.CheckConstraint("ck_maintenance_checklists_version_positive", "version >= 1");
                });

            migrationBuilder.CreateTable(
                name: "technician_teams",
                schema: "platform",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    site_id = table.Column<Guid>(type: "uuid", nullable: true),
                    name = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    description = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    created_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    updated_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    version = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_technician_teams", x => x.id);
                    table.UniqueConstraint("ak_technician_teams_tenant_id_id", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_technician_teams_id_non_empty", "id <> '00000000-0000-0000-0000-000000000000'");
                    table.CheckConstraint("ck_technician_teams_tenant_id_non_empty", "tenant_id <> '00000000-0000-0000-0000-000000000000'");
                    table.CheckConstraint("ck_technician_teams_status", "status IN ('Active', 'Archived')");
                    table.CheckConstraint("ck_technician_teams_version_positive", "version >= 1");
                    table.ForeignKey(
                        name: "fk_technician_teams_sites_tenant_id_site_id",
                        columns: x => new { x.tenant_id, x.site_id },
                        principalSchema: "platform",
                        principalTable: "sites",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "equipment_meter_readings",
                schema: "platform",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    asset_id = table.Column<Guid>(type: "uuid", nullable: false),
                    site_id = table.Column<Guid>(type: "uuid", nullable: false),
                    unit = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    reading_kind = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    raw_value = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    cumulative_total = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    epoch = table.Column<int>(type: "integer", nullable: false),
                    idempotency_key = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    notes = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    recorded_by_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    recorded_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    created_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_equipment_meter_readings", x => x.id);
                    table.CheckConstraint("ck_equipment_meter_readings_id_non_empty", "id <> '00000000-0000-0000-0000-000000000000'");
                    table.CheckConstraint("ck_equipment_meter_readings_tenant_id_non_empty", "tenant_id <> '00000000-0000-0000-0000-000000000000'");
                    table.CheckConstraint("ck_equipment_meter_readings_unit", "unit IN ('OperatingHours', 'Cycles', 'Miles', 'Kilometers', 'UnitsProduced')");
                    table.CheckConstraint("ck_equipment_meter_readings_kind", "reading_kind IN ('Cumulative', 'Incremental', 'Reset')");
                    table.CheckConstraint("ck_equipment_meter_readings_raw_non_negative", "raw_value >= 0");
                    table.CheckConstraint("ck_equipment_meter_readings_cumulative_non_negative", "cumulative_total >= 0");
                    table.CheckConstraint("ck_equipment_meter_readings_epoch_positive", "epoch >= 1");
                    table.ForeignKey(
                        name: "fk_equipment_meter_readings_assets_tenant_id_asset_id",
                        columns: x => new { x.tenant_id, x.asset_id },
                        principalSchema: "platform",
                        principalTable: "assets",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_equipment_meter_readings_sites_tenant_id_site_id",
                        columns: x => new { x.tenant_id, x.site_id },
                        principalSchema: "platform",
                        principalTable: "sites",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "maintenance_checklist_items",
                schema: "platform",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    checklist_id = table.Column<Guid>(type: "uuid", nullable: false),
                    sort_order = table.Column<int>(type: "integer", nullable: false),
                    title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    instructions = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    is_required = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_maintenance_checklist_items", x => x.id);
                    table.CheckConstraint("ck_maintenance_checklist_items_id_non_empty", "id <> '00000000-0000-0000-0000-000000000000'");
                    table.CheckConstraint("ck_maintenance_checklist_items_tenant_id_non_empty", "tenant_id <> '00000000-0000-0000-0000-000000000000'");
                    table.CheckConstraint("ck_maintenance_checklist_items_sort_order_positive", "sort_order >= 1");
                    table.ForeignKey(
                        name: "fk_maintenance_checklist_items_checklists_tenant_id_checklist_id",
                        columns: x => new { x.tenant_id, x.checklist_id },
                        principalSchema: "platform",
                        principalTable: "maintenance_checklists",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "technician_team_members",
                schema: "platform",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    team_id = table.Column<Guid>(type: "uuid", nullable: false),
                    membership_id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    is_lead = table.Column<bool>(type: "boolean", nullable: false),
                    is_active = table.Column<bool>(type: "boolean", nullable: false),
                    added_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    removed_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_technician_team_members", x => x.id);
                    table.CheckConstraint("ck_technician_team_members_id_non_empty", "id <> '00000000-0000-0000-0000-000000000000'");
                    table.CheckConstraint("ck_technician_team_members_tenant_id_non_empty", "tenant_id <> '00000000-0000-0000-0000-000000000000'");
                    table.ForeignKey(
                        name: "fk_technician_team_members_teams_tenant_id_team_id",
                        columns: x => new { x.tenant_id, x.team_id },
                        principalSchema: "platform",
                        principalTable: "technician_teams",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "maintenance_schedules",
                schema: "platform",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    description = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: false),
                    safety_guidelines = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true),
                    status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    recurrence_type = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    work_order_category = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    work_order_priority = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    estimated_duration_minutes = table.Column<int>(type: "integer", nullable: true),
                    lead_time_days = table.Column<int>(type: "integer", nullable: false),
                    site_id = table.Column<Guid>(type: "uuid", nullable: false),
                    building_id = table.Column<Guid>(type: "uuid", nullable: true),
                    floor_id = table.Column<Guid>(type: "uuid", nullable: true),
                    facility_unit_id = table.Column<Guid>(type: "uuid", nullable: true),
                    asset_id = table.Column<Guid>(type: "uuid", nullable: true),
                    checklist_id = table.Column<Guid>(type: "uuid", nullable: true),
                    default_technician_team_id = table.Column<Guid>(type: "uuid", nullable: true),
                    default_assigned_to_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    calendar_frequency = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    calendar_interval = table.Column<int>(type: "integer", nullable: true),
                    calendar_days_of_week_mask = table.Column<int>(type: "integer", nullable: true),
                    calendar_day_of_month = table.Column<int>(type: "integer", nullable: true),
                    calendar_month_of_year = table.Column<int>(type: "integer", nullable: true),
                    calendar_time_of_day_minutes = table.Column<int>(type: "integer", nullable: true),
                    calendar_time_zone_id = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    calendar_max_catch_up_occurrences = table.Column<int>(type: "integer", nullable: true),
                    runtime_meter_unit = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    runtime_threshold_interval = table.Column<decimal>(type: "numeric(18,4)", nullable: true),
                    runtime_starting_baseline_reading = table.Column<decimal>(type: "numeric(18,4)", nullable: true),
                    runtime_max_occurrences_per_batch = table.Column<int>(type: "integer", nullable: true),
                    start_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    end_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    next_due_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    last_generated_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    last_occurrence_sequence = table.Column<long>(type: "bigint", nullable: false),
                    next_runtime_threshold = table.Column<decimal>(type: "numeric(18,4)", nullable: true),
                    runtime_epoch = table.Column<int>(type: "integer", nullable: false),
                    paused_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    archived_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    last_failure_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    consecutive_failure_count = table.Column<int>(type: "integer", nullable: false),
                    last_failure_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    created_by_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    updated_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    version = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_maintenance_schedules", x => x.id);
                    table.UniqueConstraint("ak_maintenance_schedules_tenant_id_id", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_maintenance_schedules_id_non_empty", "id <> '00000000-0000-0000-0000-000000000000'");
                    table.CheckConstraint("ck_maintenance_schedules_tenant_id_non_empty", "tenant_id <> '00000000-0000-0000-0000-000000000000'");
                    table.CheckConstraint("ck_maintenance_schedules_status", "status IN ('Draft', 'Active', 'Paused', 'Archived')");
                    table.CheckConstraint("ck_maintenance_schedules_recurrence_type", "recurrence_type IN ('Calendar', 'Runtime')");
                    table.CheckConstraint("ck_maintenance_schedules_category", "work_order_category IN ('Electrical', 'Plumbing', 'Hvac', 'Mechanical', 'Structural', 'Safety', 'Cleaning', 'General')");
                    table.CheckConstraint("ck_maintenance_schedules_priority", "work_order_priority IN ('Low', 'Medium', 'High', 'Emergency')");
                    table.CheckConstraint("ck_maintenance_schedules_version_positive", "version >= 1");
                    table.CheckConstraint("ck_maintenance_schedules_lead_time_range", "lead_time_days >= 0 AND lead_time_days <= 90");
                    table.CheckConstraint("ck_maintenance_schedules_hierarchy_consistency", "(floor_id IS NULL OR building_id IS NOT NULL) AND (facility_unit_id IS NULL OR (floor_id IS NOT NULL AND building_id IS NOT NULL))");
                    table.ForeignKey(
                        name: "fk_maintenance_schedules_sites_tenant_id_site_id",
                        columns: x => new { x.tenant_id, x.site_id },
                        principalSchema: "platform",
                        principalTable: "sites",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_maintenance_schedules_buildings_tenant_id_site_id_building_id",
                        columns: x => new { x.tenant_id, x.site_id, x.building_id },
                        principalSchema: "platform",
                        principalTable: "buildings",
                        principalColumns: new[] { "tenant_id", "site_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_maintenance_schedules_floors_tenant_id_site_id_building_id_floor_id",
                        columns: x => new { x.tenant_id, x.site_id, x.building_id, x.floor_id },
                        principalSchema: "platform",
                        principalTable: "floors",
                        principalColumns: new[] { "tenant_id", "site_id", "building_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_maintenance_schedules_facility_units_tenant_id_site_id_building_id_floor_id_facility_unit_id",
                        columns: x => new { x.tenant_id, x.site_id, x.building_id, x.floor_id, x.facility_unit_id },
                        principalSchema: "platform",
                        principalTable: "facility_units",
                        principalColumns: new[] { "tenant_id", "site_id", "building_id", "floor_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_maintenance_schedules_assets_tenant_id_asset_id",
                        columns: x => new { x.tenant_id, x.asset_id },
                        principalSchema: "platform",
                        principalTable: "assets",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_maintenance_schedules_checklists_tenant_id_checklist_id",
                        columns: x => new { x.tenant_id, x.checklist_id },
                        principalSchema: "platform",
                        principalTable: "maintenance_checklists",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_maintenance_schedules_teams_tenant_id_default_technician_team_id",
                        columns: x => new { x.tenant_id, x.default_technician_team_id },
                        principalSchema: "platform",
                        principalTable: "technician_teams",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "maintenance_schedule_occurrences",
                schema: "platform",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    schedule_id = table.Column<Guid>(type: "uuid", nullable: false),
                    occurrence_key = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    sequence_number = table.Column<long>(type: "bigint", nullable: false),
                    scheduled_due_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    trigger_meter_value = table.Column<decimal>(type: "numeric(18,4)", nullable: true),
                    status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    generated_work_order_id = table.Column<Guid>(type: "uuid", nullable: true),
                    failure_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    created_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    processed_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_maintenance_schedule_occurrences", x => x.id);
                    table.UniqueConstraint("ak_maintenance_schedule_occurrences_tenant_id_id", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_maintenance_schedule_occurrences_id_non_empty", "id <> '00000000-0000-0000-0000-000000000000'");
                    table.CheckConstraint("ck_maintenance_schedule_occurrences_tenant_id_non_empty", "tenant_id <> '00000000-0000-0000-0000-000000000000'");
                    table.CheckConstraint("ck_maintenance_schedule_occurrences_status", "status IN ('Pending', 'Generated', 'Skipped', 'Failed')");
                    table.CheckConstraint("ck_maintenance_schedule_occurrences_seq_positive", "sequence_number >= 1");
                    table.ForeignKey(
                        name: "fk_maintenance_schedule_occurrences_schedules_tenant_id_schedule_id",
                        columns: x => new { x.tenant_id, x.schedule_id },
                        principalSchema: "platform",
                        principalTable: "maintenance_schedules",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.AddColumn<Guid>(
                name: "assigned_team_id",
                schema: "platform",
                table: "work_orders",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "checklist_snapshot_json",
                schema: "platform",
                table: "work_orders",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "maintenance_schedule_id",
                schema: "platform",
                table: "work_orders",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "maintenance_schedule_occurrence_id",
                schema: "platform",
                table: "work_orders",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "safety_guidelines",
                schema: "platform",
                table: "work_orders",
                type: "character varying(4000)",
                maxLength: 4000,
                nullable: true);

            // Indexes
            migrationBuilder.CreateIndex(
                name: "ix_maintenance_checklists_tenant_id_is_archived_name",
                schema: "platform",
                table: "maintenance_checklists",
                columns: new[] { "tenant_id", "is_archived", "name" });

            migrationBuilder.CreateIndex(
                name: "ix_maintenance_checklist_items_tenant_id_checklist_id",
                schema: "platform",
                table: "maintenance_checklist_items",
                columns: new[] { "tenant_id", "checklist_id" });

            migrationBuilder.CreateIndex(
                name: "ix_technician_teams_tenant_id_site_id",
                schema: "platform",
                table: "technician_teams",
                columns: new[] { "tenant_id", "site_id" });

            migrationBuilder.CreateIndex(
                name: "ix_technician_teams_tenant_id_status_name",
                schema: "platform",
                table: "technician_teams",
                columns: new[] { "tenant_id", "status", "name" });

            migrationBuilder.CreateIndex(
                name: "ix_technician_team_members_tenant_id_team_id",
                schema: "platform",
                table: "technician_team_members",
                columns: new[] { "tenant_id", "team_id" });

            migrationBuilder.CreateIndex(
                name: "ix_technician_team_members_active_unique",
                schema: "platform",
                table: "technician_team_members",
                columns: new[] { "tenant_id", "team_id", "membership_id" },
                unique: true,
                filter: "is_active = true");

            migrationBuilder.CreateIndex(
                name: "ix_equipment_meter_readings_tenant_id_asset_id",
                schema: "platform",
                table: "equipment_meter_readings",
                columns: new[] { "tenant_id", "asset_id" });

            migrationBuilder.CreateIndex(
                name: "ix_equipment_meter_readings_tenant_id_site_id",
                schema: "platform",
                table: "equipment_meter_readings",
                columns: new[] { "tenant_id", "site_id" });

            migrationBuilder.CreateIndex(
                name: "ix_equipment_meter_readings_tenant_asset_unit_epoch_recorded",
                schema: "platform",
                table: "equipment_meter_readings",
                columns: new[] { "tenant_id", "asset_id", "unit", "epoch", "recorded_at_utc" });

            migrationBuilder.CreateIndex(
                name: "ix_equipment_meter_readings_tenant_asset_idempotency",
                schema: "platform",
                table: "equipment_meter_readings",
                columns: new[] { "tenant_id", "asset_id", "idempotency_key" },
                unique: true,
                filter: "idempotency_key IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_maintenance_schedules_tenant_id_code",
                schema: "platform",
                table: "maintenance_schedules",
                columns: new[] { "tenant_id", "code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_maintenance_schedules_due_polling",
                schema: "platform",
                table: "maintenance_schedules",
                columns: new[] { "status", "recurrence_type", "next_due_at_utc" });

            migrationBuilder.CreateIndex(
                name: "ix_maintenance_schedules_tenant_id_asset_id_status_recurrence_type",
                schema: "platform",
                table: "maintenance_schedules",
                columns: new[] { "tenant_id", "asset_id", "status", "recurrence_type" });

            migrationBuilder.CreateIndex(
                name: "ix_maintenance_schedules_tenant_id_site_id",
                schema: "platform",
                table: "maintenance_schedules",
                columns: new[] { "tenant_id", "site_id" });

            migrationBuilder.CreateIndex(
                name: "ix_maintenance_schedules_tenant_id_site_id_building_id",
                schema: "platform",
                table: "maintenance_schedules",
                columns: new[] { "tenant_id", "site_id", "building_id" });

            migrationBuilder.CreateIndex(
                name: "ix_maintenance_schedules_tenant_id_site_id_building_id_floor_id",
                schema: "platform",
                table: "maintenance_schedules",
                columns: new[] { "tenant_id", "site_id", "building_id", "floor_id" });

            migrationBuilder.CreateIndex(
                name: "ix_maintenance_schedules_tenant_id_site_id_building_id_floor_id_facility_unit_id",
                schema: "platform",
                table: "maintenance_schedules",
                columns: new[] { "tenant_id", "site_id", "building_id", "floor_id", "facility_unit_id" });

            migrationBuilder.CreateIndex(
                name: "ix_maintenance_schedules_tenant_id_asset_id",
                schema: "platform",
                table: "maintenance_schedules",
                columns: new[] { "tenant_id", "asset_id" });

            migrationBuilder.CreateIndex(
                name: "ix_maintenance_schedules_tenant_id_checklist_id",
                schema: "platform",
                table: "maintenance_schedules",
                columns: new[] { "tenant_id", "checklist_id" });

            migrationBuilder.CreateIndex(
                name: "ix_maintenance_schedules_tenant_id_default_technician_team_id",
                schema: "platform",
                table: "maintenance_schedules",
                columns: new[] { "tenant_id", "default_technician_team_id" });

            migrationBuilder.CreateIndex(
                name: "ix_maintenance_schedule_occurrences_tenant_id_schedule_id",
                schema: "platform",
                table: "maintenance_schedule_occurrences",
                columns: new[] { "tenant_id", "schedule_id" });

            migrationBuilder.CreateIndex(
                name: "ix_maintenance_schedule_occurrences_unique_key",
                schema: "platform",
                table: "maintenance_schedule_occurrences",
                columns: new[] { "tenant_id", "schedule_id", "occurrence_key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_work_orders_tenant_id_assigned_team_id",
                schema: "platform",
                table: "work_orders",
                columns: new[] { "tenant_id", "assigned_team_id" });

            migrationBuilder.CreateIndex(
                name: "ix_work_orders_tenant_id_maintenance_schedule_id",
                schema: "platform",
                table: "work_orders",
                columns: new[] { "tenant_id", "maintenance_schedule_id" });

            migrationBuilder.CreateIndex(
                name: "ix_work_orders_tenant_id_maintenance_schedule_occurrence_id",
                schema: "platform",
                table: "work_orders",
                columns: new[] { "tenant_id", "maintenance_schedule_occurrence_id" },
                unique: true,
                filter: "maintenance_schedule_occurrence_id IS NOT NULL");

            migrationBuilder.AddForeignKey(
                name: "fk_work_orders_maintenance_schedules_tenant_id_maintenance_schedule_id",
                schema: "platform",
                table: "work_orders",
                columns: new[] { "tenant_id", "maintenance_schedule_id" },
                principalSchema: "platform",
                principalTable: "maintenance_schedules",
                principalColumns: new[] { "tenant_id", "id" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_work_orders_occurrences_tenant_id_occurrence_id",
                schema: "platform",
                table: "work_orders",
                columns: new[] { "tenant_id", "maintenance_schedule_occurrence_id" },
                principalSchema: "platform",
                principalTable: "maintenance_schedule_occurrences",
                principalColumns: new[] { "tenant_id", "id" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_work_orders_technician_teams_tenant_id_assigned_team_id",
                schema: "platform",
                table: "work_orders",
                columns: new[] { "tenant_id", "assigned_team_id" },
                principalSchema: "platform",
                principalTable: "technician_teams",
                principalColumns: new[] { "tenant_id", "id" },
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(name: "fk_work_orders_maintenance_schedules_tenant_id_maintenance_schedule_id", schema: "platform", table: "work_orders");
            migrationBuilder.DropForeignKey(name: "fk_work_orders_occurrences_tenant_id_occurrence_id", schema: "platform", table: "work_orders");
            migrationBuilder.DropForeignKey(name: "fk_work_orders_technician_teams_tenant_id_assigned_team_id", schema: "platform", table: "work_orders");

            migrationBuilder.DropIndex(name: "ix_work_orders_tenant_id_assigned_team_id", schema: "platform", table: "work_orders");
            migrationBuilder.DropIndex(name: "ix_work_orders_tenant_id_maintenance_schedule_id", schema: "platform", table: "work_orders");
            migrationBuilder.DropIndex(name: "ix_work_orders_tenant_id_maintenance_schedule_occurrence_id", schema: "platform", table: "work_orders");

            migrationBuilder.DropColumn(name: "assigned_team_id", schema: "platform", table: "work_orders");
            migrationBuilder.DropColumn(name: "checklist_snapshot_json", schema: "platform", table: "work_orders");
            migrationBuilder.DropColumn(name: "maintenance_schedule_id", schema: "platform", table: "work_orders");
            migrationBuilder.DropColumn(name: "maintenance_schedule_occurrence_id", schema: "platform", table: "work_orders");
            migrationBuilder.DropColumn(name: "safety_guidelines", schema: "platform", table: "work_orders");

            migrationBuilder.DropTable(name: "maintenance_schedule_occurrences", schema: "platform");
            migrationBuilder.DropTable(name: "maintenance_schedules", schema: "platform");
            migrationBuilder.DropTable(name: "technician_team_members", schema: "platform");
            migrationBuilder.DropTable(name: "maintenance_checklist_items", schema: "platform");
            migrationBuilder.DropTable(name: "equipment_meter_readings", schema: "platform");
            migrationBuilder.DropTable(name: "technician_teams", schema: "platform");
            migrationBuilder.DropTable(name: "maintenance_checklists", schema: "platform");
        }
    }
}

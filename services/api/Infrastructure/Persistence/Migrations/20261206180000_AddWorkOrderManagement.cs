using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MaintenX.Api.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddWorkOrderManagement : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddUniqueConstraint(
                name: "ak_tenant_memberships_tenant_id_id",
                schema: "platform",
                table: "tenant_memberships",
                columns: new[] { "tenant_id", "id" });

            migrationBuilder.CreateTable(
                name: "tenant_site_assignments",
                schema: "platform",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    membership_id = table.Column<Guid>(type: "uuid", nullable: false),
                    site_id = table.Column<Guid>(type: "uuid", nullable: false),
                    granted_by_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    granted_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    revoked_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    version = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_tenant_site_assignments", x => x.id);
                    table.CheckConstraint("ck_tenant_site_assignments_id_non_empty", "id <> '00000000-0000-0000-0000-000000000000'");
                    table.CheckConstraint("ck_tenant_site_assignments_tenant_id_non_empty", "tenant_id <> '00000000-0000-0000-0000-000000000000'");
                    table.CheckConstraint("ck_tenant_site_assignments_version_positive", "version >= 1");
                    table.ForeignKey(
                        name: "fk_tenant_site_assignments_sites_tenant_id_site_id",
                        columns: x => new { x.tenant_id, x.site_id },
                        principalSchema: "platform",
                        principalTable: "sites",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_tenant_site_assignments_tenant_memberships_tenant_id_membership_id",
                        columns: x => new { x.tenant_id, x.membership_id },
                        principalSchema: "platform",
                        principalTable: "tenant_memberships",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "work_orders",
                schema: "platform",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    reference_number = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    description = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: false),
                    category = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    priority = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    requester_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    assigned_to_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    site_id = table.Column<Guid>(type: "uuid", nullable: false),
                    building_id = table.Column<Guid>(type: "uuid", nullable: true),
                    floor_id = table.Column<Guid>(type: "uuid", nullable: true),
                    facility_unit_id = table.Column<Guid>(type: "uuid", nullable: true),
                    asset_id = table.Column<Guid>(type: "uuid", nullable: true),
                    idempotency_key = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    reported_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    triaged_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    assigned_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    scheduled_start_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    scheduled_due_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    actual_started_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    completed_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    verified_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    verified_by_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    closed_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    cancelled_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    resolution_summary = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    verification_notes = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    cancellation_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    hold_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    reopen_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    labor_minutes = table.Column<int>(type: "integer", nullable: false),
                    labor_cost = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    parts_cost = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    created_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    updated_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    version = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_work_orders", x => x.id);
                    table.UniqueConstraint("ak_work_orders_tenant_id_id", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_work_orders_category", "category IN ('Electrical', 'Plumbing', 'Hvac', 'Mechanical', 'Structural', 'Safety', 'Cleaning', 'General')");
                    table.CheckConstraint("ck_work_orders_hierarchy_consistency", "(floor_id IS NULL OR building_id IS NOT NULL) AND (facility_unit_id IS NULL OR (floor_id IS NOT NULL AND building_id IS NOT NULL))");
                    table.CheckConstraint("ck_work_orders_id_non_empty", "id <> '00000000-0000-0000-0000-000000000000'");
                    table.CheckConstraint("ck_work_orders_labor_cost_non_negative", "labor_cost >= 0");
                    table.CheckConstraint("ck_work_orders_labor_minutes_non_negative", "labor_minutes >= 0");
                    table.CheckConstraint("ck_work_orders_parts_cost_non_negative", "parts_cost >= 0");
                    table.CheckConstraint("ck_work_orders_priority", "priority IN ('Low', 'Medium', 'High', 'Emergency')");
                    table.CheckConstraint("ck_work_orders_status", "status IN ('Open', 'Triaged', 'Assigned', 'InProgress', 'OnHold', 'PendingVerification', 'Closed', 'Reopened', 'Cancelled')");
                    table.CheckConstraint("ck_work_orders_tenant_id_non_empty", "tenant_id <> '00000000-0000-0000-0000-000000000000'");
                    table.CheckConstraint("ck_work_orders_version_positive", "version >= 1");
                    table.ForeignKey(
                        name: "fk_work_orders_assets_tenant_id_asset_id",
                        columns: x => new { x.tenant_id, x.asset_id },
                        principalSchema: "platform",
                        principalTable: "assets",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_work_orders_buildings_tenant_id_site_id_building_id",
                        columns: x => new { x.tenant_id, x.site_id, x.building_id },
                        principalSchema: "platform",
                        principalTable: "buildings",
                        principalColumns: new[] { "tenant_id", "site_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_work_orders_facility_units_tenant_id_site_id_building_id_floor_id_facility_unit_id",
                        columns: x => new { x.tenant_id, x.site_id, x.building_id, x.floor_id, x.facility_unit_id },
                        principalSchema: "platform",
                        principalTable: "facility_units",
                        principalColumns: new[] { "tenant_id", "site_id", "building_id", "floor_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_work_orders_floors_tenant_id_site_id_building_id_floor_id",
                        columns: x => new { x.tenant_id, x.site_id, x.building_id, x.floor_id },
                        principalSchema: "platform",
                        principalTable: "floors",
                        principalColumns: new[] { "tenant_id", "site_id", "building_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_work_orders_sites_tenant_id_site_id",
                        columns: x => new { x.tenant_id, x.site_id },
                        principalSchema: "platform",
                        principalTable: "sites",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "work_order_histories",
                schema: "platform",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    work_order_id = table.Column<Guid>(type: "uuid", nullable: false),
                    actor_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    action = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    previous_status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    resulting_status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    previous_assignee_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    resulting_assignee_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    occurred_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    resulting_version = table.Column<long>(type: "bigint", nullable: false),
                    correlation_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_work_order_histories", x => x.id);
                    table.CheckConstraint("ck_work_order_histories_id_non_empty", "id <> '00000000-0000-0000-0000-000000000000'");
                    table.CheckConstraint("ck_work_order_histories_resulting_version_positive", "resulting_version >= 1");
                    table.CheckConstraint("ck_work_order_histories_tenant_id_non_empty", "tenant_id <> '00000000-0000-0000-0000-000000000000'");
                    table.ForeignKey(
                        name: "fk_work_order_histories_work_orders_tenant_id_work_order_id",
                        columns: x => new { x.tenant_id, x.work_order_id },
                        principalSchema: "platform",
                        principalTable: "work_orders",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_tenant_site_assignments_tenant_id_membership_id",
                schema: "platform",
                table: "tenant_site_assignments",
                columns: new[] { "tenant_id", "membership_id" });

            migrationBuilder.CreateIndex(
                name: "ix_tenant_site_assignments_tenant_id_membership_id_site_id_active",
                schema: "platform",
                table: "tenant_site_assignments",
                columns: new[] { "tenant_id", "membership_id", "site_id" },
                unique: true,
                filter: "revoked_at_utc IS NULL");

            migrationBuilder.CreateIndex(
                name: "ix_tenant_site_assignments_tenant_id_site_id",
                schema: "platform",
                table: "tenant_site_assignments",
                columns: new[] { "tenant_id", "site_id" });

            migrationBuilder.CreateIndex(
                name: "ix_work_order_histories_tenant_id_work_order_id",
                schema: "platform",
                table: "work_order_histories",
                columns: new[] { "tenant_id", "work_order_id" });

            migrationBuilder.CreateIndex(
                name: "ix_work_order_histories_tenant_id_work_order_id_occurred_at_utc",
                schema: "platform",
                table: "work_order_histories",
                columns: new[] { "tenant_id", "work_order_id", "occurred_at_utc" });

            migrationBuilder.CreateIndex(
                name: "ix_work_orders_tenant_id_asset_id",
                schema: "platform",
                table: "work_orders",
                columns: new[] { "tenant_id", "asset_id" });

            migrationBuilder.CreateIndex(
                name: "ix_work_orders_tenant_id_assigned_to_user_id_status",
                schema: "platform",
                table: "work_orders",
                columns: new[] { "tenant_id", "assigned_to_user_id", "status" });

            migrationBuilder.CreateIndex(
                name: "ix_work_orders_tenant_id_idempotency_key",
                schema: "platform",
                table: "work_orders",
                columns: new[] { "tenant_id", "idempotency_key" },
                unique: true,
                filter: "idempotency_key IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_work_orders_tenant_id_priority",
                schema: "platform",
                table: "work_orders",
                columns: new[] { "tenant_id", "priority" });

            migrationBuilder.CreateIndex(
                name: "ix_work_orders_tenant_id_reference_number",
                schema: "platform",
                table: "work_orders",
                columns: new[] { "tenant_id", "reference_number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_work_orders_tenant_id_requester_user_id_status",
                schema: "platform",
                table: "work_orders",
                columns: new[] { "tenant_id", "requester_user_id", "status" });

            migrationBuilder.CreateIndex(
                name: "ix_work_orders_tenant_id_site_id",
                schema: "platform",
                table: "work_orders",
                columns: new[] { "tenant_id", "site_id" });

            migrationBuilder.CreateIndex(
                name: "ix_work_orders_tenant_id_site_id_building_id",
                schema: "platform",
                table: "work_orders",
                columns: new[] { "tenant_id", "site_id", "building_id" });

            migrationBuilder.CreateIndex(
                name: "ix_work_orders_tenant_id_site_id_building_id_floor_id",
                schema: "platform",
                table: "work_orders",
                columns: new[] { "tenant_id", "site_id", "building_id", "floor_id" });

            migrationBuilder.CreateIndex(
                name: "ix_work_orders_tenant_id_site_id_building_id_floor_id_facility_unit_id",
                schema: "platform",
                table: "work_orders",
                columns: new[] { "tenant_id", "site_id", "building_id", "floor_id", "facility_unit_id" });

            migrationBuilder.CreateIndex(
                name: "ix_work_orders_tenant_id_status",
                schema: "platform",
                table: "work_orders",
                columns: new[] { "tenant_id", "status" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "tenant_site_assignments",
                schema: "platform");

            migrationBuilder.DropTable(
                name: "work_order_histories",
                schema: "platform");

            migrationBuilder.DropTable(
                name: "work_orders",
                schema: "platform");

            migrationBuilder.DropUniqueConstraint(
                name: "ak_tenant_memberships_tenant_id_id",
                schema: "platform",
                table: "tenant_memberships");
        }
    }
}

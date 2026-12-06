using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MaintenX.Api.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddEquipmentAssetCatalog : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddUniqueConstraint(
                name: "ak_facility_units_tenant_id_site_id_building_id_floor_id_id",
                schema: "platform",
                table: "facility_units",
                columns: new[] { "tenant_id", "site_id", "building_id", "floor_id", "id" });

            migrationBuilder.CreateTable(
                name: "asset_categories",
                schema: "platform",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    name = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    description = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    archived_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    created_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    updated_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    version = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_asset_categories", x => x.id);
                    table.UniqueConstraint("ak_asset_categories_tenant_id_id", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_asset_categories_id_non_empty", "id <> '00000000-0000-0000-0000-000000000000'");
                    table.CheckConstraint("ck_asset_categories_status", "status IN ('Active', 'Archived')");
                    table.CheckConstraint("ck_asset_categories_tenant_id_non_empty", "tenant_id <> '00000000-0000-0000-0000-000000000000'");
                    table.CheckConstraint("ck_asset_categories_version_positive", "version >= 1");
                    table.ForeignKey(
                        name: "fk_asset_categories_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalSchema: "platform",
                        principalTable: "tenants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "assets",
                schema: "platform",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    category_id = table.Column<Guid>(type: "uuid", nullable: false),
                    asset_tag = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    name = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    description = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    manufacturer = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    model_number = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    serial_number = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    site_id = table.Column<Guid>(type: "uuid", nullable: false),
                    building_id = table.Column<Guid>(type: "uuid", nullable: true),
                    floor_id = table.Column<Guid>(type: "uuid", nullable: true),
                    facility_unit_id = table.Column<Guid>(type: "uuid", nullable: true),
                    purchase_date = table.Column<DateOnly>(type: "date", nullable: true),
                    installation_date = table.Column<DateOnly>(type: "date", nullable: true),
                    warranty_start_date = table.Column<DateOnly>(type: "date", nullable: true),
                    warranty_end_date = table.Column<DateOnly>(type: "date", nullable: true),
                    warranty_provider = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: true),
                    warranty_notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    archived_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    created_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    updated_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    version = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_assets", x => x.id);
                    table.UniqueConstraint("ak_assets_tenant_id_id", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_assets_hierarchy_consistency", "(floor_id IS NULL OR building_id IS NOT NULL) AND (facility_unit_id IS NULL OR (floor_id IS NOT NULL AND building_id IS NOT NULL))");
                    table.CheckConstraint("ck_assets_id_non_empty", "id <> '00000000-0000-0000-0000-000000000000'");
                    table.CheckConstraint("ck_assets_installation_after_purchase", "purchase_date IS NULL OR installation_date IS NULL OR installation_date >= purchase_date");
                    table.CheckConstraint("ck_assets_status", "status IN ('Operational', 'UnderMaintenance', 'OutOfService', 'Retired', 'Archived')");
                    table.CheckConstraint("ck_assets_tenant_id_non_empty", "tenant_id <> '00000000-0000-0000-0000-000000000000'");
                    table.CheckConstraint("ck_assets_version_positive", "version >= 1");
                    table.CheckConstraint("ck_assets_warranty_date_order", "warranty_start_date IS NULL OR warranty_end_date IS NULL OR warranty_end_date >= warranty_start_date");
                    table.ForeignKey(
                        name: "fk_assets_asset_categories_tenant_id_category_id",
                        columns: x => new { x.tenant_id, x.category_id },
                        principalSchema: "platform",
                        principalTable: "asset_categories",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_assets_buildings_tenant_id_site_id_building_id",
                        columns: x => new { x.tenant_id, x.site_id, x.building_id },
                        principalSchema: "platform",
                        principalTable: "buildings",
                        principalColumns: new[] { "tenant_id", "site_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_assets_facility_units_tenant_id_site_id_building_id_floor_id_facility_unit_id",
                        columns: x => new { x.tenant_id, x.site_id, x.building_id, x.floor_id, x.facility_unit_id },
                        principalSchema: "platform",
                        principalTable: "facility_units",
                        principalColumns: new[] { "tenant_id", "site_id", "building_id", "floor_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_assets_floors_tenant_id_site_id_building_id_floor_id",
                        columns: x => new { x.tenant_id, x.site_id, x.building_id, x.floor_id },
                        principalSchema: "platform",
                        principalTable: "floors",
                        principalColumns: new[] { "tenant_id", "site_id", "building_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_assets_sites_tenant_id_site_id",
                        columns: x => new { x.tenant_id, x.site_id },
                        principalSchema: "platform",
                        principalTable: "sites",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "asset_lifecycle_histories",
                schema: "platform",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    asset_id = table.Column<Guid>(type: "uuid", nullable: false),
                    actor_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    action = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    previous_status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    resulting_status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    previous_site_id = table.Column<Guid>(type: "uuid", nullable: true),
                    previous_building_id = table.Column<Guid>(type: "uuid", nullable: true),
                    previous_floor_id = table.Column<Guid>(type: "uuid", nullable: true),
                    previous_facility_unit_id = table.Column<Guid>(type: "uuid", nullable: true),
                    resulting_site_id = table.Column<Guid>(type: "uuid", nullable: false),
                    resulting_building_id = table.Column<Guid>(type: "uuid", nullable: true),
                    resulting_floor_id = table.Column<Guid>(type: "uuid", nullable: true),
                    resulting_facility_unit_id = table.Column<Guid>(type: "uuid", nullable: true),
                    reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    occurred_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    resulting_version = table.Column<long>(type: "bigint", nullable: false),
                    correlation_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_asset_lifecycle_histories", x => x.id);
                    table.CheckConstraint("ck_asset_lifecycle_histories_id_non_empty", "id <> '00000000-0000-0000-0000-000000000000'");
                    table.CheckConstraint("ck_asset_lifecycle_histories_resulting_version_positive", "resulting_version >= 1");
                    table.CheckConstraint("ck_asset_lifecycle_histories_tenant_id_non_empty", "tenant_id <> '00000000-0000-0000-0000-000000000000'");
                    table.ForeignKey(
                        name: "fk_asset_lifecycle_histories_assets_tenant_id_asset_id",
                        columns: x => new { x.tenant_id, x.asset_id },
                        principalSchema: "platform",
                        principalTable: "assets",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_asset_categories_tenant_id_code",
                schema: "platform",
                table: "asset_categories",
                columns: new[] { "tenant_id", "code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_asset_categories_tenant_id_status",
                schema: "platform",
                table: "asset_categories",
                columns: new[] { "tenant_id", "status" });

            migrationBuilder.CreateIndex(
                name: "ix_asset_lifecycle_histories_tenant_id_asset_id",
                schema: "platform",
                table: "asset_lifecycle_histories",
                columns: new[] { "tenant_id", "asset_id" });

            migrationBuilder.CreateIndex(
                name: "ix_asset_lifecycle_histories_tenant_id_asset_id_occurred_at_utc",
                schema: "platform",
                table: "asset_lifecycle_histories",
                columns: new[] { "tenant_id", "asset_id", "occurred_at_utc" });

            migrationBuilder.CreateIndex(
                name: "ix_assets_tenant_id_asset_tag",
                schema: "platform",
                table: "assets",
                columns: new[] { "tenant_id", "asset_tag" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_assets_tenant_id_category_id",
                schema: "platform",
                table: "assets",
                columns: new[] { "tenant_id", "category_id" });

            migrationBuilder.CreateIndex(
                name: "ix_assets_tenant_id_site_id",
                schema: "platform",
                table: "assets",
                columns: new[] { "tenant_id", "site_id" });

            migrationBuilder.CreateIndex(
                name: "ix_assets_tenant_id_site_id_building_id",
                schema: "platform",
                table: "assets",
                columns: new[] { "tenant_id", "site_id", "building_id" });

            migrationBuilder.CreateIndex(
                name: "ix_assets_tenant_id_site_id_building_id_floor_id",
                schema: "platform",
                table: "assets",
                columns: new[] { "tenant_id", "site_id", "building_id", "floor_id" });

            migrationBuilder.CreateIndex(
                name: "ix_assets_tenant_id_site_id_building_id_floor_id_facility_unit_id",
                schema: "platform",
                table: "assets",
                columns: new[] { "tenant_id", "site_id", "building_id", "floor_id", "facility_unit_id" });

            migrationBuilder.CreateIndex(
                name: "ix_assets_tenant_id_status",
                schema: "platform",
                table: "assets",
                columns: new[] { "tenant_id", "status" });

            migrationBuilder.CreateIndex(
                name: "ix_assets_tenant_id_warranty_end_date",
                schema: "platform",
                table: "assets",
                columns: new[] { "tenant_id", "warranty_end_date" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "asset_lifecycle_histories",
                schema: "platform");

            migrationBuilder.DropTable(
                name: "assets",
                schema: "platform");

            migrationBuilder.DropTable(
                name: "asset_categories",
                schema: "platform");

            migrationBuilder.DropUniqueConstraint(
                name: "ak_facility_units_tenant_id_site_id_building_id_floor_id_id",
                schema: "platform",
                table: "facility_units");
        }
    }
}

using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MaintenX.Api.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddFacilitiesSpatialHierarchy : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "sites",
                schema: "platform",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    name = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    description = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    address_line_1 = table.Column<string>(type: "character varying(250)", maxLength: 250, nullable: true),
                    city = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    state_province = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    postal_code = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    country = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    time_zone_id = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    contact_name = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: true),
                    contact_email = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    contact_phone = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    archived_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    created_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    updated_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    version = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_sites", x => x.id);
                    table.UniqueConstraint("ak_sites_tenant_id_id", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_sites_id_non_empty", "id <> '00000000-0000-0000-0000-000000000000'");
                    table.CheckConstraint("ck_sites_status", "status IN ('Active', 'Archived')");
                    table.CheckConstraint("ck_sites_tenant_id_non_empty", "tenant_id <> '00000000-0000-0000-0000-000000000000'");
                    table.CheckConstraint("ck_sites_version_positive", "version >= 1");
                    table.ForeignKey(
                        name: "fk_sites_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalSchema: "platform",
                        principalTable: "tenants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "buildings",
                schema: "platform",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    site_id = table.Column<Guid>(type: "uuid", nullable: false),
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
                    table.PrimaryKey("pk_buildings", x => x.id);
                    table.UniqueConstraint("ak_buildings_tenant_id_site_id_id", x => new { x.tenant_id, x.site_id, x.id });
                    table.CheckConstraint("ck_buildings_id_non_empty", "id <> '00000000-0000-0000-0000-000000000000'");
                    table.CheckConstraint("ck_buildings_status", "status IN ('Active', 'Archived')");
                    table.CheckConstraint("ck_buildings_tenant_id_non_empty", "tenant_id <> '00000000-0000-0000-0000-000000000000'");
                    table.CheckConstraint("ck_buildings_version_positive", "version >= 1");
                    table.ForeignKey(
                        name: "fk_buildings_sites_tenant_id_site_id",
                        columns: x => new { x.tenant_id, x.site_id },
                        principalSchema: "platform",
                        principalTable: "sites",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "floors",
                schema: "platform",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    site_id = table.Column<Guid>(type: "uuid", nullable: false),
                    building_id = table.Column<Guid>(type: "uuid", nullable: false),
                    floor_number = table.Column<int>(type: "integer", nullable: false),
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
                    table.PrimaryKey("pk_floors", x => x.id);
                    table.UniqueConstraint("ak_floors_tenant_id_site_id_building_id_id", x => new { x.tenant_id, x.site_id, x.building_id, x.id });
                    table.CheckConstraint("ck_floors_id_non_empty", "id <> '00000000-0000-0000-0000-000000000000'");
                    table.CheckConstraint("ck_floors_number_range", "floor_number >= -20 AND floor_number <= 200");
                    table.CheckConstraint("ck_floors_status", "status IN ('Active', 'Archived')");
                    table.CheckConstraint("ck_floors_tenant_id_non_empty", "tenant_id <> '00000000-0000-0000-0000-000000000000'");
                    table.CheckConstraint("ck_floors_version_positive", "version >= 1");
                    table.ForeignKey(
                        name: "fk_floors_buildings_tenant_id_site_id_building_id",
                        columns: x => new { x.tenant_id, x.site_id, x.building_id },
                        principalSchema: "platform",
                        principalTable: "buildings",
                        principalColumns: new[] { "tenant_id", "site_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "facility_units",
                schema: "platform",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    site_id = table.Column<Guid>(type: "uuid", nullable: false),
                    building_id = table.Column<Guid>(type: "uuid", nullable: false),
                    floor_id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    name = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    unit_type = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    description = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    archived_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    created_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    updated_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    version = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_facility_units", x => x.id);
                    table.CheckConstraint("ck_facility_units_id_non_empty", "id <> '00000000-0000-0000-0000-000000000000'");
                    table.CheckConstraint("ck_facility_units_status", "status IN ('Active', 'Archived')");
                    table.CheckConstraint("ck_facility_units_tenant_id_non_empty", "tenant_id <> '00000000-0000-0000-0000-000000000000'");
                    table.CheckConstraint("ck_facility_units_version_positive", "version >= 1");
                    table.ForeignKey(
                        name: "fk_facility_units_floors_tenant_id_site_id_building_id_floor_id",
                        columns: x => new { x.tenant_id, x.site_id, x.building_id, x.floor_id },
                        principalSchema: "platform",
                        principalTable: "floors",
                        principalColumns: new[] { "tenant_id", "site_id", "building_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_buildings_tenant_id_site_id_code",
                schema: "platform",
                table: "buildings",
                columns: new[] { "tenant_id", "site_id", "code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_buildings_tenant_id_site_id_status",
                schema: "platform",
                table: "buildings",
                columns: new[] { "tenant_id", "site_id", "status" });

            migrationBuilder.CreateIndex(
                name: "ix_facility_units_tenant_id_floor_id_code",
                schema: "platform",
                table: "facility_units",
                columns: new[] { "tenant_id", "floor_id", "code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_facility_units_tenant_id_floor_id_status",
                schema: "platform",
                table: "facility_units",
                columns: new[] { "tenant_id", "floor_id", "status" });

            migrationBuilder.CreateIndex(
                name: "ix_floors_tenant_id_building_id_code",
                schema: "platform",
                table: "floors",
                columns: new[] { "tenant_id", "building_id", "code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_floors_tenant_id_building_id_floor_number",
                schema: "platform",
                table: "floors",
                columns: new[] { "tenant_id", "building_id", "floor_number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_sites_tenant_id_code",
                schema: "platform",
                table: "sites",
                columns: new[] { "tenant_id", "code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_sites_tenant_id_status",
                schema: "platform",
                table: "sites",
                columns: new[] { "tenant_id", "status" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(name: "facility_units", schema: "platform");
            migrationBuilder.DropTable(name: "floors", schema: "platform");
            migrationBuilder.DropTable(name: "buildings", schema: "platform");
            migrationBuilder.DropTable(name: "sites", schema: "platform");
        }
    }
}

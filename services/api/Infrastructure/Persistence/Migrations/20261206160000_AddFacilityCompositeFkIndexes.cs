using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MaintenX.Api.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddFacilityCompositeFkIndexes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "ix_floors_tenant_id_site_id_building_id",
                schema: "platform",
                table: "floors",
                columns: new[] { "tenant_id", "site_id", "building_id" });

            migrationBuilder.CreateIndex(
                name: "ix_facility_units_tenant_id_site_id_building_id_floor_id",
                schema: "platform",
                table: "facility_units",
                columns: new[] { "tenant_id", "site_id", "building_id", "floor_id" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_facility_units_tenant_id_site_id_building_id_floor_id",
                schema: "platform",
                table: "facility_units");

            migrationBuilder.DropIndex(
                name: "ix_floors_tenant_id_site_id_building_id",
                schema: "platform",
                table: "floors");
        }
    }
}

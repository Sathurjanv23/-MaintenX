using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MaintenX.Api.Infrastructure.Persistence.Migrations
{
    public partial class AddWorkOrderSafetyAcknowledgements : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "work_order_safety_acknowledgements",
                schema: "platform",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    work_order_id = table.Column<Guid>(type: "uuid", nullable: false),
                    technician_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    safety_snapshot_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    safety_guidelines_snapshot = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: false),
                    is_confirmed = table.Column<bool>(type: "boolean", nullable: false),
                    acknowledged_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    created_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_work_order_safety_acknowledgements", x => x.id);
                    table.ForeignKey(
                        name: "fk_wo_safety_ack_work_orders_tenant_id_work_order_id",
                        columns: x => new { x.tenant_id, x.work_order_id },
                        principalSchema: "platform",
                        principalTable: "work_orders",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_wo_safety_ack_tenant_wo_tech_hash_unique",
                schema: "platform",
                table: "work_order_safety_acknowledgements",
                columns: new[] { "tenant_id", "work_order_id", "technician_user_id", "safety_snapshot_hash" },
                unique: true);
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "work_order_safety_acknowledgements",
                schema: "platform");
        }
    }
}

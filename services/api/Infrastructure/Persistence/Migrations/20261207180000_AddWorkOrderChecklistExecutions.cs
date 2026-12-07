using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MaintenX.Api.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddWorkOrderChecklistExecutions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "work_order_checklist_executions",
                schema: "platform",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    work_order_id = table.Column<Guid>(type: "uuid", nullable: false),
                    checklist_item_key = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    snapshot_version = table.Column<long>(type: "bigint", nullable: false),
                    is_required_snapshot = table.Column<bool>(type: "boolean", nullable: false),
                    is_completed = table.Column<bool>(type: "boolean", nullable: false),
                    response_value = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    completed_by_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    completed_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    created_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    updated_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    version = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_work_order_checklist_executions", x => x.id);
                    table.ForeignKey(
                        name: "fk_wo_chk_exec_work_orders_tenant_wo",
                        columns: x => new { x.tenant_id, x.work_order_id },
                        principalSchema: "platform",
                        principalTable: "work_orders",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_wo_chk_exec_tenant_wo_item_unique",
                schema: "platform",
                table: "work_order_checklist_executions",
                columns: new[] { "tenant_id", "work_order_id", "checklist_item_key" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "work_order_checklist_executions",
                schema: "platform");
        }
    }
}

using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MaintenX.Api.Infrastructure.Persistence.Migrations
{
    public partial class AddMobileSyncOperationReceipts : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "mobile_sync_operation_receipts",
                schema: "platform",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    actor_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    work_order_id = table.Column<Guid>(type: "uuid", nullable: false),
                    idempotency_key = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    operation_type = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    payload_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    http_status_code = table.Column<int>(type: "integer", nullable: false),
                    response_json = table.Column<string>(type: "character varying(8000)", maxLength: 8000, nullable: false),
                    resulting_version = table.Column<long>(type: "bigint", nullable: true),
                    processed_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    created_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_mobile_sync_operation_receipts", x => x.id);
                    table.ForeignKey(
                        name: "fk_mob_sync_receipt_work_orders_tenant_id_work_order_id",
                        columns: x => new { x.tenant_id, x.work_order_id },
                        principalSchema: "platform",
                        principalTable: "work_orders",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_mob_sync_receipt_tenant_actor_idem_unique",
                schema: "platform",
                table: "mobile_sync_operation_receipts",
                columns: new[] { "tenant_id", "actor_user_id", "idempotency_key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_mobile_sync_operation_receipts_tenant_id_work_order_id",
                schema: "platform",
                table: "mobile_sync_operation_receipts",
                columns: new[] { "tenant_id", "work_order_id" });
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "mobile_sync_operation_receipts",
                schema: "platform");
        }
    }
}

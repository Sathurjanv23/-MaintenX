using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MaintenX.Api.Infrastructure.Persistence.Migrations
{
    public partial class AddSparePartsInventoryFoundation : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "spare_parts",
                schema: "platform",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    sku = table.Column<string>(type: "character varying(48)", maxLength: 48, nullable: false),
                    name = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    description = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    unit_of_measure = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    unit_cost = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    reorder_point = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    created_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    updated_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    version = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_spare_parts", x => x.id);
                    table.UniqueConstraint("ak_spare_parts_tenant_id", x => new { x.tenant_id, x.id });
                });

            migrationBuilder.CreateTable(
                name: "inventory_stores",
                schema: "platform",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    site_id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    name = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    description = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    created_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    updated_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    version = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_inventory_stores", x => x.id);
                    table.UniqueConstraint("ak_inventory_stores_tenant_id", x => new { x.tenant_id, x.id });
                    table.ForeignKey(
                        name: "fk_inventory_stores_site",
                        columns: x => new { x.tenant_id, x.site_id },
                        principalSchema: "platform",
                        principalTable: "sites",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "inventory_stock_balances",
                schema: "platform",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    store_id = table.Column<Guid>(type: "uuid", nullable: false),
                    part_id = table.Column<Guid>(type: "uuid", nullable: false),
                    on_hand_quantity = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    reserved_quantity = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    updated_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    version = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_inventory_stock_balances", x => x.id);
                    table.CheckConstraint("ck_inventory_balances_on_hand_non_negative", "on_hand_quantity >= 0");
                    table.CheckConstraint("ck_inventory_balances_reserved_le_on_hand", "reserved_quantity <= on_hand_quantity");
                    table.CheckConstraint("ck_inventory_balances_reserved_non_negative", "reserved_quantity >= 0");
                    table.ForeignKey(
                        name: "fk_inventory_stock_balances_part",
                        columns: x => new { x.tenant_id, x.part_id },
                        principalSchema: "platform",
                        principalTable: "spare_parts",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_inventory_stock_balances_store",
                        columns: x => new { x.tenant_id, x.store_id },
                        principalSchema: "platform",
                        principalTable: "inventory_stores",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "inventory_movements",
                schema: "platform",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    store_id = table.Column<Guid>(type: "uuid", nullable: false),
                    part_id = table.Column<Guid>(type: "uuid", nullable: false),
                    movement_type = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    quantity = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    unit_cost_snapshot = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    total_cost_snapshot = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    balance_after_on_hand = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    idempotency_key = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    work_order_id = table.Column<Guid>(type: "uuid", nullable: true),
                    transfer_pair_id = table.Column<Guid>(type: "uuid", nullable: true),
                    reversed_movement_id = table.Column<Guid>(type: "uuid", nullable: true),
                    notes = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    actor_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_inventory_movements", x => x.id);
                    table.CheckConstraint("ck_inventory_movements_qty_positive", "quantity > 0");
                    table.ForeignKey(
                        name: "fk_inventory_movements_part",
                        columns: x => new { x.tenant_id, x.part_id },
                        principalSchema: "platform",
                        principalTable: "spare_parts",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_inventory_movements_store",
                        columns: x => new { x.tenant_id, x.store_id },
                        principalSchema: "platform",
                        principalTable: "inventory_stores",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "work_order_part_reservations",
                schema: "platform",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    work_order_id = table.Column<Guid>(type: "uuid", nullable: false),
                    store_id = table.Column<Guid>(type: "uuid", nullable: false),
                    part_id = table.Column<Guid>(type: "uuid", nullable: false),
                    reserved_quantity = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    consumed_quantity = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    unit_cost_snapshot = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    created_by_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    updated_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    version = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_work_order_part_reservations", x => x.id);
                    table.ForeignKey(
                        name: "fk_wo_part_res_part",
                        columns: x => new { x.tenant_id, x.part_id },
                        principalSchema: "platform",
                        principalTable: "spare_parts",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_wo_part_res_store",
                        columns: x => new { x.tenant_id, x.store_id },
                        principalSchema: "platform",
                        principalTable: "inventory_stores",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_wo_part_res_work_order",
                        columns: x => new { x.tenant_id, x.work_order_id },
                        principalSchema: "platform",
                        principalTable: "work_orders",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_spare_parts_tenant_sku_unique",
                schema: "platform",
                table: "spare_parts",
                columns: new[] { "tenant_id", "sku" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_inventory_stores_tenant_code_unique",
                schema: "platform",
                table: "inventory_stores",
                columns: new[] { "tenant_id", "code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_inventory_stores_tenant_site",
                schema: "platform",
                table: "inventory_stores",
                columns: new[] { "tenant_id", "site_id" });

            migrationBuilder.CreateIndex(
                name: "ix_inventory_balances_tenant_part",
                schema: "platform",
                table: "inventory_stock_balances",
                columns: new[] { "tenant_id", "part_id" });

            migrationBuilder.CreateIndex(
                name: "ix_inventory_balances_tenant_store_part_unique",
                schema: "platform",
                table: "inventory_stock_balances",
                columns: new[] { "tenant_id", "store_id", "part_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_inventory_movements_tenant_part",
                schema: "platform",
                table: "inventory_movements",
                columns: new[] { "tenant_id", "part_id" });

            migrationBuilder.CreateIndex(
                name: "ix_inventory_movements_tenant_store_idempotency_unique",
                schema: "platform",
                table: "inventory_movements",
                columns: new[] { "tenant_id", "store_id", "idempotency_key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_inventory_movements_tenant_work_order",
                schema: "platform",
                table: "inventory_movements",
                columns: new[] { "tenant_id", "work_order_id" });

            migrationBuilder.CreateIndex(
                name: "ix_wo_part_res_tenant_part",
                schema: "platform",
                table: "work_order_part_reservations",
                columns: new[] { "tenant_id", "part_id" });

            migrationBuilder.CreateIndex(
                name: "ix_wo_part_res_tenant_store",
                schema: "platform",
                table: "work_order_part_reservations",
                columns: new[] { "tenant_id", "store_id" });

            migrationBuilder.CreateIndex(
                name: "ix_wo_part_res_tenant_wo",
                schema: "platform",
                table: "work_order_part_reservations",
                columns: new[] { "tenant_id", "work_order_id" });
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(name: "work_order_part_reservations", schema: "platform");
            migrationBuilder.DropTable(name: "inventory_movements", schema: "platform");
            migrationBuilder.DropTable(name: "inventory_stock_balances", schema: "platform");
            migrationBuilder.DropTable(name: "inventory_stores", schema: "platform");
            migrationBuilder.DropTable(name: "spare_parts", schema: "platform");
        }
    }
}

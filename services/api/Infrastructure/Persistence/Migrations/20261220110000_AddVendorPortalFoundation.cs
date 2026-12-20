using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MaintenX.Api.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddVendorPortalFoundation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "vendor_organizations",
                schema: "platform",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    name = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    trade_specialty = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    contact_email = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    created_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    updated_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    version = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_vendor_organizations", x => x.id);
                    table.UniqueConstraint("ak_vendor_organizations_tenant_id", x => new { x.tenant_id, x.id });
                });

            migrationBuilder.CreateTable(
                name: "vendor_contact_grants",
                schema: "platform",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    vendor_organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    granted_by_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    granted_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    expires_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    revoked_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    version = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_vendor_contact_grants", x => x.id);
                    table.ForeignKey(
                        name: "fk_vendor_contact_grants_vendor",
                        columns: x => new { x.tenant_id, x.vendor_organization_id },
                        principalSchema: "platform",
                        principalTable: "vendor_organizations",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "vendor_work_order_assignments",
                schema: "platform",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    vendor_organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    work_order_id = table.Column<Guid>(type: "uuid", nullable: false),
                    assigned_by_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    quote_amount = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: true),
                    invoice_reference = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: true),
                    invoice_amount = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: true),
                    vendor_notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    assigned_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    acknowledged_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    completed_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    revoked_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    updated_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    version = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_vendor_work_order_assignments", x => x.id);
                    table.CheckConstraint("ck_vendor_wo_assign_invoice_nonnegative", "invoice_amount IS NULL OR invoice_amount >= 0");
                    table.CheckConstraint("ck_vendor_wo_assign_quote_nonnegative", "quote_amount IS NULL OR quote_amount >= 0");
                    table.ForeignKey(
                        name: "fk_vendor_wo_assign_vendor",
                        columns: x => new { x.tenant_id, x.vendor_organization_id },
                        principalSchema: "platform",
                        principalTable: "vendor_organizations",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_vendor_wo_assign_work_order",
                        columns: x => new { x.tenant_id, x.work_order_id },
                        principalSchema: "platform",
                        principalTable: "work_orders",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_vendor_organizations_tenant_code_unique",
                schema: "platform",
                table: "vendor_organizations",
                columns: new[] { "tenant_id", "code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_vendor_contact_grants_tenant_user_vendor",
                schema: "platform",
                table: "vendor_contact_grants",
                columns: new[] { "tenant_id", "user_id", "vendor_organization_id" });

            migrationBuilder.CreateIndex(
                name: "ix_vendor_contact_grants_tenant_vendor",
                schema: "platform",
                table: "vendor_contact_grants",
                columns: new[] { "tenant_id", "vendor_organization_id" });

            migrationBuilder.CreateIndex(
                name: "ix_vendor_wo_assign_tenant_vendor_wo",
                schema: "platform",
                table: "vendor_work_order_assignments",
                columns: new[] { "tenant_id", "vendor_organization_id", "work_order_id" });

            migrationBuilder.CreateIndex(
                name: "ix_vendor_wo_assign_tenant_wo",
                schema: "platform",
                table: "vendor_work_order_assignments",
                columns: new[] { "tenant_id", "work_order_id" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "vendor_work_order_assignments",
                schema: "platform");

            migrationBuilder.DropTable(
                name: "vendor_contact_grants",
                schema: "platform");

            migrationBuilder.DropTable(
                name: "vendor_organizations",
                schema: "platform");
        }
    }
}

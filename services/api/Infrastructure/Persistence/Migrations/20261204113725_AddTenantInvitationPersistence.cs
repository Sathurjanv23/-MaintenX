using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MaintenX.Api.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddTenantInvitationPersistence : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "tenant_invitations",
                schema: "platform",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    invitee_email = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    invited_role = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    token_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    invited_by_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    accepted_by_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    accepted_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    revoked_by_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    revoked_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    expires_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    created_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    updated_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    version = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_tenant_invitations", x => x.id);
                    table.CheckConstraint("ck_tenant_invitations_id_non_empty", "id <> '00000000-0000-0000-0000-000000000000'");
                    table.CheckConstraint("ck_tenant_invitations_invited_by_non_empty", "invited_by_user_id <> '00000000-0000-0000-0000-000000000000'");
                    table.CheckConstraint("ck_tenant_invitations_invited_role", "invited_role IN ('Administrator', 'Member')");
                    table.CheckConstraint("ck_tenant_invitations_status", "status IN ('Pending', 'Accepted', 'Revoked', 'Expired')");
                    table.CheckConstraint("ck_tenant_invitations_tenant_id_non_empty", "tenant_id <> '00000000-0000-0000-0000-000000000000'");
                    table.CheckConstraint("ck_tenant_invitations_version_positive", "version >= 1");
                    table.ForeignKey(
                        name: "fk_tenant_invitations_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalSchema: "platform",
                        principalTable: "tenants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_tenant_invitations_tenant_email_pending",
                schema: "platform",
                table: "tenant_invitations",
                columns: new[] { "tenant_id", "invitee_email" },
                unique: true,
                filter: "status = 'Pending'");

            migrationBuilder.CreateIndex(
                name: "ix_tenant_invitations_token_hash",
                schema: "platform",
                table: "tenant_invitations",
                column: "token_hash",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "tenant_invitations",
                schema: "platform");
        }
    }
}

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MaintenX.Api.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddPlatformAdminRevocationAuditEventType : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_security_audit_events_event_type",
                schema: "platform",
                table: "security_audit_events");

            migrationBuilder.AddCheckConstraint(
                name: "ck_security_audit_events_event_type",
                schema: "platform",
                table: "security_audit_events",
                sql: "event_type IN ('UserRegistered', 'LoginSuccess', 'LoginFailed', 'AccountLockedOut', 'TokenRefreshed', 'TokenReplayDetected', 'SessionRevoked', 'PasswordChanged', 'SecurityStampRotated', 'UserSuspended', 'UserReactivated', 'UserDeactivated', 'PlatformAdministratorBootstrapped', 'PlatformAdministratorRevoked')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_security_audit_events_event_type",
                schema: "platform",
                table: "security_audit_events");

            migrationBuilder.AddCheckConstraint(
                name: "ck_security_audit_events_event_type",
                schema: "platform",
                table: "security_audit_events",
                sql: "event_type IN ('UserRegistered', 'LoginSuccess', 'LoginFailed', 'AccountLockedOut', 'TokenRefreshed', 'TokenReplayDetected', 'SessionRevoked', 'PasswordChanged', 'SecurityStampRotated', 'UserSuspended', 'UserReactivated', 'UserDeactivated', 'PlatformAdministratorBootstrapped')");
        }
    }
}

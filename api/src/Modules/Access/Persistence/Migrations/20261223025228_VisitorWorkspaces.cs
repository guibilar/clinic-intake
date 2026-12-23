using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ClinicIntake.Modules.Access.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class VisitorWorkspaces : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_staff_workspace",
                schema: "access",
                table: "staff");

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "expires_at",
                schema: "access",
                table: "workspace",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<byte[]>(
                name: "token_hash",
                schema: "access",
                table: "workspace",
                type: "bytea",
                nullable: true);

            migrationBuilder.UpdateData(
                schema: "access",
                table: "workspace",
                keyColumn: "id",
                keyValue: new Guid("0193e2a0-0000-7000-8000-000000000001"),
                columns: new[] { "expires_at", "token_hash" },
                values: new object[] { null, null });

            migrationBuilder.CreateIndex(
                name: "ix_workspace_expiry",
                schema: "access",
                table: "workspace",
                column: "expires_at");

            migrationBuilder.CreateIndex(
                name: "ux_workspace_token",
                schema: "access",
                table: "workspace",
                column: "token_hash",
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "fk_staff_workspace",
                schema: "access",
                table: "staff",
                column: "workspace_id",
                principalSchema: "access",
                principalTable: "workspace",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            // The cleanup service has its own role, which can only find and delete rows.
            migrationBuilder.Sql(
                """
                GRANT USAGE ON SCHEMA access TO clinic_cleanup;
                GRANT SELECT (id, expires_at), DELETE ON access.workspace TO clinic_cleanup;
                GRANT SELECT (expires_at), DELETE ON access.staff_session TO clinic_cleanup;
                REVOKE DELETE ON access.workspace, access.staff FROM clinic_app;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                REVOKE ALL ON ALL TABLES IN SCHEMA access FROM clinic_cleanup;
                REVOKE ALL ON SCHEMA access FROM clinic_cleanup;
                GRANT DELETE ON access.workspace, access.staff TO clinic_app;
                """);
            migrationBuilder.DropForeignKey(
                name: "fk_staff_workspace",
                schema: "access",
                table: "staff");

            migrationBuilder.DropIndex(
                name: "ix_workspace_expiry",
                schema: "access",
                table: "workspace");

            migrationBuilder.DropIndex(
                name: "ux_workspace_token",
                schema: "access",
                table: "workspace");

            migrationBuilder.DropColumn(
                name: "expires_at",
                schema: "access",
                table: "workspace");

            migrationBuilder.DropColumn(
                name: "token_hash",
                schema: "access",
                table: "workspace");

            migrationBuilder.AddForeignKey(
                name: "fk_staff_workspace",
                schema: "access",
                table: "staff",
                column: "workspace_id",
                principalSchema: "access",
                principalTable: "workspace",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }
    }
}

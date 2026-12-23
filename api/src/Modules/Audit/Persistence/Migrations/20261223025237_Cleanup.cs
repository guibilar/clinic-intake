using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ClinicIntake.Modules.Audit.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Cleanup : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // The cleanup service has its own role, which can only find and delete rows.
            migrationBuilder.Sql(
                """
                GRANT USAGE ON SCHEMA audit TO clinic_cleanup;
                GRANT SELECT (workspace_id), DELETE ON audit.audit_entry TO clinic_cleanup;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                REVOKE ALL ON ALL TABLES IN SCHEMA audit FROM clinic_cleanup;
                REVOKE ALL ON SCHEMA audit FROM clinic_cleanup;
                """);
        }
    }
}

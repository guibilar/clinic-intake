using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ClinicIntake.Modules.Intake.Persistence.Migrations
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
                GRANT USAGE ON SCHEMA intake TO clinic_cleanup;
                -- Without the answers.
                GRANT SELECT (workspace_id, started_at, submitted_at), DELETE ON intake.response TO clinic_cleanup;
                GRANT SELECT (expires_at), DELETE ON intake.patient_session TO clinic_cleanup;
                REVOKE DELETE ON intake.response, intake.flag FROM clinic_app;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                REVOKE ALL ON ALL TABLES IN SCHEMA intake FROM clinic_cleanup;
                REVOKE ALL ON SCHEMA intake FROM clinic_cleanup;
                GRANT DELETE ON intake.response, intake.flag TO clinic_app;
                """);
        }
    }
}

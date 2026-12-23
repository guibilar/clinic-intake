using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ClinicIntake.Modules.Integrations.Persistence.Migrations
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
                GRANT USAGE ON SCHEMA integrations TO clinic_cleanup;
                GRANT SELECT (workspace_id), DELETE ON integrations.delivery, integrations.simulator_mode TO clinic_cleanup;
                GRANT SELECT (expires_at), DELETE ON integrations.lookup_cache TO clinic_cleanup;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                REVOKE ALL ON ALL TABLES IN SCHEMA integrations FROM clinic_cleanup;
                REVOKE ALL ON SCHEMA integrations FROM clinic_cleanup;
                """);
        }
    }
}

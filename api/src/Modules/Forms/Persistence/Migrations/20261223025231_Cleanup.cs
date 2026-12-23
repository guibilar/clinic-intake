using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ClinicIntake.Modules.Forms.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Cleanup : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_form_version_form",
                schema: "forms",
                table: "form_version");

            migrationBuilder.DropForeignKey(
                name: "fk_form_version_section_form_version",
                schema: "forms",
                table: "form_version_section");

            migrationBuilder.DropForeignKey(
                name: "fk_section_version_section",
                schema: "forms",
                table: "section_version");

            migrationBuilder.AddForeignKey(
                name: "fk_form_version_form",
                schema: "forms",
                table: "form_version",
                column: "form_id",
                principalSchema: "forms",
                principalTable: "form",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_form_version_section_form_version",
                schema: "forms",
                table: "form_version_section",
                column: "form_version_id",
                principalSchema: "forms",
                principalTable: "form_version",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_section_version_section",
                schema: "forms",
                table: "section_version",
                column: "section_id",
                principalSchema: "forms",
                principalTable: "section",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            // The cleanup service has its own role, which can only find and delete rows.
            migrationBuilder.Sql(
                """
                GRANT USAGE ON SCHEMA forms TO clinic_cleanup;
                GRANT SELECT (workspace_id), DELETE ON forms.form, forms.section TO clinic_cleanup;
                -- Their versions go with them, and the application must not delete a published version.
                REVOKE DELETE ON forms.form, forms.section FROM clinic_app;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                REVOKE ALL ON ALL TABLES IN SCHEMA forms FROM clinic_cleanup;
                REVOKE ALL ON SCHEMA forms FROM clinic_cleanup;
                GRANT DELETE ON forms.form, forms.section TO clinic_app;
                """);
            migrationBuilder.DropForeignKey(
                name: "fk_form_version_form",
                schema: "forms",
                table: "form_version");

            migrationBuilder.DropForeignKey(
                name: "fk_form_version_section_form_version",
                schema: "forms",
                table: "form_version_section");

            migrationBuilder.DropForeignKey(
                name: "fk_section_version_section",
                schema: "forms",
                table: "section_version");

            migrationBuilder.AddForeignKey(
                name: "fk_form_version_form",
                schema: "forms",
                table: "form_version",
                column: "form_id",
                principalSchema: "forms",
                principalTable: "form",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_form_version_section_form_version",
                schema: "forms",
                table: "form_version_section",
                column: "form_version_id",
                principalSchema: "forms",
                principalTable: "form_version",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_section_version_section",
                schema: "forms",
                table: "section_version",
                column: "section_id",
                principalSchema: "forms",
                principalTable: "section",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }
    }
}

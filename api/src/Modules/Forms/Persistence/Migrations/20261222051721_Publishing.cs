using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ClinicIntake.Modules.Forms.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Publishing : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "published_by",
                schema: "forms",
                table: "form_version",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "source_item",
                schema: "forms",
                table: "form_version",
                type: "jsonb",
                nullable: false,
                defaultValue: "[]");

            migrationBuilder.CreateTable(
                name: "form_draft",
                schema: "forms",
                columns: table => new
                {
                    form_id = table.Column<Guid>(type: "uuid", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    title = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    item = table.Column<string>(type: "jsonb", nullable: false),
                    revision = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_form_draft", x => x.form_id);
                    table.ForeignKey(
                        name: "fk_form_draft_owner",
                        column: x => x.form_id,
                        principalSchema: "forms",
                        principalTable: "form",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "section",
                schema: "forms",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    slug = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_section", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "section_draft",
                schema: "forms",
                columns: table => new
                {
                    section_id = table.Column<Guid>(type: "uuid", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    title = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    item = table.Column<string>(type: "jsonb", nullable: false),
                    revision = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_section_draft", x => x.section_id);
                    table.ForeignKey(
                        name: "fk_section_draft_owner",
                        column: x => x.section_id,
                        principalSchema: "forms",
                        principalTable: "section",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "section_version",
                schema: "forms",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    section_id = table.Column<Guid>(type: "uuid", nullable: false),
                    number = table.Column<int>(type: "integer", nullable: false),
                    title = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    item = table.Column<string>(type: "jsonb", nullable: false),
                    published_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    published_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_section_version", x => x.id);
                    table.ForeignKey(
                        name: "fk_section_version_section",
                        column: x => x.section_id,
                        principalSchema: "forms",
                        principalTable: "section",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "form_version_section",
                schema: "forms",
                columns: table => new
                {
                    form_version_id = table.Column<Guid>(type: "uuid", nullable: false),
                    section_version_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_form_version_section", x => new { x.form_version_id, x.section_version_id });
                    table.ForeignKey(
                        name: "fk_form_version_section_form_version",
                        column: x => x.form_version_id,
                        principalSchema: "forms",
                        principalTable: "form_version",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_form_version_section_section_version",
                        column: x => x.section_version_id,
                        principalSchema: "forms",
                        principalTable: "section_version",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_form_version_section_section_version",
                schema: "forms",
                table: "form_version_section",
                column: "section_version_id");

            migrationBuilder.CreateIndex(
                name: "ux_section_workspace_slug",
                schema: "forms",
                table: "section",
                columns: new[] { "workspace_id", "slug" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ux_section_version_section_number",
                schema: "forms",
                table: "section_version",
                columns: new[] { "section_id", "number" },
                unique: true);

            // A version from before this release contains no reference, so its source is its own content.
            migrationBuilder.Sql("UPDATE forms.form_version SET source_item = definition -> 'item';");

            // As with a form version: the application role can only read and add these rows.
            migrationBuilder.Sql(
                "REVOKE UPDATE, DELETE ON forms.section_version, forms.form_version_section FROM clinic_app;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "form_draft",
                schema: "forms");

            migrationBuilder.DropTable(
                name: "form_version_section",
                schema: "forms");

            migrationBuilder.DropTable(
                name: "section_draft",
                schema: "forms");

            migrationBuilder.DropTable(
                name: "section_version",
                schema: "forms");

            migrationBuilder.DropTable(
                name: "section",
                schema: "forms");

            migrationBuilder.DropColumn(
                name: "published_by",
                schema: "forms",
                table: "form_version");

            migrationBuilder.DropColumn(
                name: "source_item",
                schema: "forms",
                table: "form_version");
        }
    }
}

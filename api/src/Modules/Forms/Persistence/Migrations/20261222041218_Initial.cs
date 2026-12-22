using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ClinicIntake.Modules.Forms.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Initial : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "forms");

            migrationBuilder.CreateTable(
                name: "form",
                schema: "forms",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    slug = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    active_version_id = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_form", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "form_version",
                schema: "forms",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    form_id = table.Column<Guid>(type: "uuid", nullable: false),
                    number = table.Column<int>(type: "integer", nullable: false),
                    definition = table.Column<string>(type: "jsonb", nullable: false),
                    content_hash = table.Column<byte[]>(type: "bytea", nullable: false),
                    published_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_form_version", x => x.id);
                    table.ForeignKey(
                        name: "fk_form_version_form",
                        column: x => x.form_id,
                        principalSchema: "forms",
                        principalTable: "form",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_form_active_version",
                schema: "forms",
                table: "form",
                column: "active_version_id");

            migrationBuilder.CreateIndex(
                name: "ux_form_workspace_slug",
                schema: "forms",
                table: "form",
                columns: new[] { "workspace_id", "slug" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ux_form_version_form_number",
                schema: "forms",
                table: "form_version",
                columns: new[] { "form_id", "number" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "fk_form_active_version",
                schema: "forms",
                table: "form",
                column: "active_version_id",
                principalSchema: "forms",
                principalTable: "form_version",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            // A published version never changes. The application role can only read and add versions.
            migrationBuilder.Sql("REVOKE UPDATE, DELETE ON forms.form_version FROM clinic_app;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_form_active_version",
                schema: "forms",
                table: "form");

            migrationBuilder.DropTable(
                name: "form_version",
                schema: "forms");

            migrationBuilder.DropTable(
                name: "form",
                schema: "forms");
        }
    }
}

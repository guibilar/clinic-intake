using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ClinicIntake.Modules.Intake.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Review : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "reviewed_at",
                schema: "intake",
                table: "response",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "reviewed_by",
                schema: "intake",
                table: "response",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_response_workspace_submitted",
                schema: "intake",
                table: "response",
                columns: new[] { "workspace_id", "submitted_at", "id" },
                filter: "submitted_at IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_response_workspace_submitted",
                schema: "intake",
                table: "response");

            migrationBuilder.DropColumn(
                name: "reviewed_at",
                schema: "intake",
                table: "response");

            migrationBuilder.DropColumn(
                name: "reviewed_by",
                schema: "intake",
                table: "response");
        }
    }
}

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kapwa.Core.Migrations
{
    /// <inheritdoc />
    public partial class RenameCitationNameDescriptionToNotes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.RenameColumn(
                name: "Description",
                table: "CitationNames",
                newName: "Notes");

            migrationBuilder.AlterColumn<string>(
                name: "Notes",
                table: "CitationNames",
                type: "text",
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(4000)",
                oldMaxLength: 4000,
                oldNullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Fails, rather than cutting text, when a name's notes are longer than a description could be.
            migrationBuilder.AlterColumn<string>(
                name: "Notes",
                table: "CitationNames",
                type: "character varying(4000)",
                maxLength: 4000,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "text",
                oldNullable: true);

            migrationBuilder.RenameColumn(
                name: "Notes",
                table: "CitationNames",
                newName: "Description");
        }
    }
}

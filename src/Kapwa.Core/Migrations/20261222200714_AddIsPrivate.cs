using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kapwa.Core.Migrations
{
    /// <inheritdoc />
    public partial class AddIsPrivate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "IsPrivate",
                table: "Sources",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "IsPrivate",
                table: "ResearchNotes",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "IsPrivate",
                table: "Citations",
                type: "boolean",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "IsPrivate",
                table: "Sources");

            migrationBuilder.DropColumn(
                name: "IsPrivate",
                table: "ResearchNotes");

            migrationBuilder.DropColumn(
                name: "IsPrivate",
                table: "Citations");
        }
    }
}

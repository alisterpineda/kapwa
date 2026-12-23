using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kapwa.Core.Migrations
{
    /// <inheritdoc />
    public partial class ShareExternalIds : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_ExternalIds_PersonId",
                table: "ExternalIds");

            migrationBuilder.DropIndex(
                name: "IX_ExternalIds_System_Value",
                table: "ExternalIds");

            migrationBuilder.CreateIndex(
                name: "IX_ExternalIds_PersonId_System_Value",
                table: "ExternalIds",
                columns: new[] { "PersonId", "System", "Value" },
                unique: true,
                filter: "\"DeletedAt\" IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_ExternalIds_System_Value",
                table: "ExternalIds",
                columns: new[] { "System", "Value" },
                filter: "\"DeletedAt\" IS NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_ExternalIds_PersonId_System_Value",
                table: "ExternalIds");

            migrationBuilder.DropIndex(
                name: "IX_ExternalIds_System_Value",
                table: "ExternalIds");

            migrationBuilder.CreateIndex(
                name: "IX_ExternalIds_PersonId",
                table: "ExternalIds",
                column: "PersonId");

            migrationBuilder.CreateIndex(
                name: "IX_ExternalIds_System_Value",
                table: "ExternalIds",
                columns: new[] { "System", "Value" },
                unique: true,
                filter: "\"DeletedAt\" IS NULL");
        }
    }
}

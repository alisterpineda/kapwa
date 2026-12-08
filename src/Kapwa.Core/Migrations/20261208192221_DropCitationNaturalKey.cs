using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kapwa.Core.Migrations
{
    /// <inheritdoc />
    public partial class DropCitationNaturalKey : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Citations_SourceId_Film_ImageNumber_EntryNumber",
                table: "Citations");

            migrationBuilder.CreateIndex(
                name: "IX_Citations_SourceId",
                table: "Citations",
                column: "SourceId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Citations_SourceId",
                table: "Citations");

            migrationBuilder.CreateIndex(
                name: "IX_Citations_SourceId_Film_ImageNumber_EntryNumber",
                table: "Citations",
                columns: new[] { "SourceId", "Film", "ImageNumber", "EntryNumber" },
                unique: true,
                filter: "\"DeletedAt\" IS NULL");
        }
    }
}

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kapwa.Core.Migrations
{
    /// <inheritdoc />
    public partial class MediaUniqueByCopy : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Media_CitationId_Sha256",
                table: "Media");

            migrationBuilder.CreateIndex(
                name: "IX_Media_CitationHoldingId_Sha256",
                table: "Media",
                columns: new[] { "CitationHoldingId", "Sha256" },
                unique: true,
                filter: "\"DeletedAt\" IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Media_CitationId",
                table: "Media",
                column: "CitationId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Media_CitationHoldingId_Sha256",
                table: "Media");

            migrationBuilder.DropIndex(
                name: "IX_Media_CitationId",
                table: "Media");

            migrationBuilder.CreateIndex(
                name: "IX_Media_CitationId_Sha256",
                table: "Media",
                columns: new[] { "CitationId", "Sha256" },
                unique: true,
                filter: "\"DeletedAt\" IS NULL");
        }
    }
}

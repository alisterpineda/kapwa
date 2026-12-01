using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kapwa.Core.Migrations
{
    /// <inheritdoc />
    public partial class UniqueRepositoryNames : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Repositories_TreeId",
                table: "Repositories");

            migrationBuilder.CreateIndex(
                name: "IX_Repositories_TreeId_Name",
                table: "Repositories",
                columns: new[] { "TreeId", "Name" },
                unique: true,
                filter: "\"DeletedAt\" IS NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Repositories_TreeId_Name",
                table: "Repositories");

            migrationBuilder.CreateIndex(
                name: "IX_Repositories_TreeId",
                table: "Repositories",
                column: "TreeId");
        }
    }
}

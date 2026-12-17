using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kapwa.Core.Migrations
{
    /// <inheritdoc />
    public partial class AddNamePartSearchText : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "SearchText",
                table: "NameParts",
                type: "character varying(512)",
                maxLength: 512,
                nullable: false,
                defaultValue: "");

            // Close to TextNormalizer.Normalize: decomposed, stripped of Latin accents, lowercased, whitespace collapsed. The
            // API corrects what this misses, such as other scripts' marks, with SearchTextRefresh once migrations are applied.
            migrationBuilder.Sql(
                """
                UPDATE "NameParts" SET "SearchText" =
                    btrim(regexp_replace(lower(regexp_replace(normalize("Value", NFD), '[̀-ͯ]', '', 'g')), '\s+', ' ', 'g'));
                """);

            migrationBuilder.CreateIndex(
                name: "IX_NameParts_SearchText",
                table: "NameParts",
                column: "SearchText");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_NameParts_SearchText",
                table: "NameParts");

            migrationBuilder.DropColumn(
                name: "SearchText",
                table: "NameParts");
        }
    }
}

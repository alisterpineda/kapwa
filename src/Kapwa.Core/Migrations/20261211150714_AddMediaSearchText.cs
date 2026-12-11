using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kapwa.Core.Migrations
{
    /// <inheritdoc />
    public partial class AddMediaSearchText : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "SearchText",
                table: "Media",
                type: "text",
                nullable: false,
                defaultValue: "");

            migrationBuilder.Sql(
                """
                UPDATE "Media" SET "SearchText" =
                    btrim(regexp_replace(lower(regexp_replace(normalize(coalesce("FileName", ''), NFD), '[\u0300-\u036f]', '', 'g')), '\s+', ' ', 'g'))
                    || E'\n' ||
                    btrim(regexp_replace(lower(regexp_replace(normalize(coalesce("Caption", ''), NFD), '[\u0300-\u036f]', '', 'g')), '\s+', ' ', 'g'));
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "SearchText",
                table: "Media");
        }
    }
}

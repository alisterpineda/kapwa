using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kapwa.Core.Migrations
{
    /// <summary>
    /// Gives source files and citation images one name that can be changed, keeps the file name they were uploaded with as their
    /// original file name, and gives source files notes. A caption becomes the name; one too long for a name keeps the file name as
    /// the name and moves to the file's notes, or for a citation image to the end of its citation's notes.
    /// </summary>
    public partial class NameAndNotesOnMedia : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.RenameColumn(
                name: "FileName",
                table: "Media",
                newName: "OriginalFileName");

            migrationBuilder.RenameColumn(
                name: "FileName",
                table: "CitationImages",
                newName: "OriginalFileName");

            migrationBuilder.AddColumn<string>(
                name: "Name",
                table: "Media",
                type: "character varying(512)",
                maxLength: 512,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Notes",
                table: "Media",
                type: "character varying(65536)",
                maxLength: 65536,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Name",
                table: "CitationImages",
                type: "character varying(512)",
                maxLength: 512,
                nullable: true);

            migrationBuilder.Sql(
                """
                UPDATE "Media" SET
                    "Name" = CASE WHEN length(btrim("Caption")) BETWEEN 1 AND 512 THEN btrim("Caption") ELSE "OriginalFileName" END,
                    "Notes" = CASE WHEN length(btrim("Caption")) > 512 THEN btrim("Caption") END;

                UPDATE "Citations" c SET "Notes" = concat_ws(E'\n\n', NULLIF(c."Notes", ''), i."Caption")
                FROM (
                    SELECT "CitationId", string_agg(btrim("Caption"), E'\n\n' ORDER BY "CreatedAt", "Id") AS "Caption"
                    FROM "CitationImages"
                    WHERE length(btrim("Caption")) > 512 AND "DeletedAt" IS NULL
                    GROUP BY "CitationId"
                ) i
                WHERE c."Id" = i."CitationId";

                UPDATE "CitationImages" SET
                    "Name" = CASE WHEN length(btrim("Caption")) BETWEEN 1 AND 512 THEN btrim("Caption") ELSE "OriginalFileName" END;

                UPDATE "Media" SET "SearchText" =
                    btrim(regexp_replace(lower(regexp_replace(normalize(coalesce("Name", ''), NFD), '[\u0300-\u036f]', '', 'g')), '\s+', ' ', 'g'))
                    || E'\n' ||
                    btrim(regexp_replace(lower(regexp_replace(normalize(coalesce("OriginalFileName", ''), NFD), '[\u0300-\u036f]', '', 'g')), '\s+', ' ', 'g'));

                UPDATE "CitationImages" SET "SearchText" =
                    btrim(regexp_replace(lower(regexp_replace(normalize(coalesce("Name", ''), NFD), '[\u0300-\u036f]', '', 'g')), '\s+', ' ', 'g'))
                    || E'\n' ||
                    btrim(regexp_replace(lower(regexp_replace(normalize(coalesce("OriginalFileName", ''), NFD), '[\u0300-\u036f]', '', 'g')), '\s+', ' ', 'g'));
                """);

            migrationBuilder.DropColumn(
                name: "Caption",
                table: "Media");

            migrationBuilder.DropColumn(
                name: "Caption",
                table: "CitationImages");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Caption",
                table: "Media",
                type: "character varying(4000)",
                maxLength: 4000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Caption",
                table: "CitationImages",
                type: "character varying(4000)",
                maxLength: 4000,
                nullable: true);

            // A name that differs from the original file name goes back to being the caption; notes have nowhere to go.
            migrationBuilder.Sql(
                """
                UPDATE "Media" SET "Caption" = "Name" WHERE "Name" IS DISTINCT FROM "OriginalFileName";
                UPDATE "CitationImages" SET "Caption" = "Name" WHERE "Name" IS DISTINCT FROM "OriginalFileName";
                """);

            migrationBuilder.DropColumn(
                name: "Name",
                table: "Media");

            migrationBuilder.DropColumn(
                name: "Notes",
                table: "Media");

            migrationBuilder.DropColumn(
                name: "Name",
                table: "CitationImages");

            migrationBuilder.RenameColumn(
                name: "OriginalFileName",
                table: "Media",
                newName: "FileName");

            migrationBuilder.RenameColumn(
                name: "OriginalFileName",
                table: "CitationImages",
                newName: "FileName");

            migrationBuilder.Sql(
                """
                UPDATE "Media" SET "SearchText" =
                    btrim(regexp_replace(lower(regexp_replace(normalize(coalesce("FileName", ''), NFD), '[\u0300-\u036f]', '', 'g')), '\s+', ' ', 'g'))
                    || E'\n' ||
                    btrim(regexp_replace(lower(regexp_replace(normalize(coalesce("Caption", ''), NFD), '[\u0300-\u036f]', '', 'g')), '\s+', ' ', 'g'));

                UPDATE "CitationImages" SET "SearchText" =
                    btrim(regexp_replace(lower(regexp_replace(normalize(coalesce("FileName", ''), NFD), '[\u0300-\u036f]', '', 'g')), '\s+', ' ', 'g'))
                    || E'\n' ||
                    btrim(regexp_replace(lower(regexp_replace(normalize(coalesce("Caption", ''), NFD), '[\u0300-\u036f]', '', 'g')), '\s+', ' ', 'g'));
                """);
        }
    }
}

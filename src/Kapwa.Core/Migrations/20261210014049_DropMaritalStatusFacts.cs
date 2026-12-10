using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kapwa.Core.Migrations
{
    /// <inheritdoc />
    public partial class DropMaritalStatusFacts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                CREATE TEMP TABLE marital_status_links AS
                SELECT l."Id" AS link_id, l."CitationId" AS citation_id, l."Position" AS position
                FROM "CitationLinks" l
                JOIN "Facts" f ON f."Id" = l."FactId"
                WHERE f."Type" = 'marital_status';

                DELETE FROM "CitationLinks"
                WHERE "Id" IN (SELECT link_id FROM marital_status_links);

                UPDATE "CitationLinks" l
                SET "Position" = l."Position" - (
                    SELECT count(*) FROM marital_status_links g
                    WHERE g.citation_id = l."CitationId" AND g.position < l."Position"
                )
                WHERE l."FactId" IS NOT NULL
                  AND EXISTS (
                    SELECT 1 FROM marital_status_links g
                    WHERE g.citation_id = l."CitationId" AND g.position < l."Position"
                );

                DELETE FROM "FactParticipants"
                WHERE "FactId" IN (SELECT "Id" FROM "Facts" WHERE "Type" = 'marital_status');

                DELETE FROM "Facts"
                WHERE "Type" = 'marital_status';

                DROP TABLE marital_status_links;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {

        }
    }
}

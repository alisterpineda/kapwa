using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kapwa.Core.Migrations
{
    /// <inheritdoc />
    public partial class DropLegitimacyFacts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                CREATE TEMP TABLE legitimacy_links AS
                SELECT l."Id" AS link_id, l."CitationId" AS citation_id, l."Position" AS position
                FROM "CitationLinks" l
                JOIN "Facts" f ON f."Id" = l."FactId"
                WHERE f."Type" = 'legitimacy';

                DELETE FROM "CitationLinks"
                WHERE "Id" IN (SELECT link_id FROM legitimacy_links);

                UPDATE "CitationLinks" l
                SET "Position" = l."Position" - (
                    SELECT count(*) FROM legitimacy_links g
                    WHERE g.citation_id = l."CitationId" AND g.position < l."Position"
                )
                WHERE l."FactId" IS NOT NULL
                  AND EXISTS (
                    SELECT 1 FROM legitimacy_links g
                    WHERE g.citation_id = l."CitationId" AND g.position < l."Position"
                );

                DELETE FROM "FactParticipants"
                WHERE "FactId" IN (SELECT "Id" FROM "Facts" WHERE "Type" = 'legitimacy');

                DELETE FROM "Facts"
                WHERE "Type" = 'legitimacy';

                DROP TABLE legitimacy_links;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {

        }
    }
}

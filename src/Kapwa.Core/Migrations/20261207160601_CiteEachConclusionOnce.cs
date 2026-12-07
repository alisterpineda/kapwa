using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kapwa.Core.Migrations
{
    /// <inheritdoc />
    public partial class CiteEachConclusionOnce : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                -- A citation that cites one fact or relationship more than once keeps the link at its lowest position; the
                -- others are removed, since a link carries nothing of its own.
                UPDATE "CitationLinks" l
                SET "DeletedAt" = now()
                FROM (
                    SELECT "Id", row_number() OVER (
                        PARTITION BY "CitationId", "FactId", "RelationshipId" ORDER BY "Position", "Id") AS n
                    FROM "CitationLinks"
                    WHERE "DeletedAt" IS NULL
                ) ranked
                WHERE ranked."Id" = l."Id" AND ranked.n > 1;
                """);

            migrationBuilder.CreateIndex(
                name: "IX_CitationLinks_CitationId_FactId",
                table: "CitationLinks",
                columns: new[] { "CitationId", "FactId" },
                unique: true,
                filter: "\"DeletedAt\" IS NULL AND \"FactId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_CitationLinks_CitationId_RelationshipId",
                table: "CitationLinks",
                columns: new[] { "CitationId", "RelationshipId" },
                unique: true,
                filter: "\"DeletedAt\" IS NULL AND \"RelationshipId\" IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_CitationLinks_CitationId_FactId",
                table: "CitationLinks");

            migrationBuilder.DropIndex(
                name: "IX_CitationLinks_CitationId_RelationshipId",
                table: "CitationLinks");
        }
    }
}

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kapwa.Core.Migrations
{
    /// <inheritdoc />
    public partial class DropCoupleRelationships : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                -- Remember every citation link of a couple, live or deleted, with its citation and position.
                CREATE TEMP TABLE couple_links AS
                SELECT l."Id" AS link_id, l."CitationId" AS citation_id, l."Position" AS position
                FROM "CitationLinks" l
                JOIN "Relationships" r ON r."Id" = l."RelationshipId"
                WHERE r."Kind" = 'couple';

                -- Each pair of people joined by a live couple, in either order.
                CREATE TEMP TABLE couple_pairs AS
                SELECT LEAST(r."FromPersonId", r."ToPersonId") AS person_a,
                       GREATEST(r."FromPersonId", r."ToPersonId") AS person_b,
                       min(r."CreatedAt") AS first_created,
                       NULL::uuid AS fact_id,
                       false AS inserted
                FROM "Relationships" r
                WHERE r."Kind" = 'couple' AND r."DeletedAt" IS NULL
                GROUP BY LEAST(r."FromPersonId", r."ToPersonId"), GREATEST(r."FromPersonId", r."ToPersonId");

                -- Every live marriage fact that already holds both people of a pair.
                CREATE TEMP TABLE pair_marriages AS
                SELECT cp.person_a, cp.person_b, f."Id" AS fact_id, f."Order" AS fact_order
                FROM couple_pairs cp
                JOIN "Facts" f ON f."Type" = 'marriage' AND f."DeletedAt" IS NULL
                WHERE EXISTS (SELECT 1 FROM "FactParticipants" p WHERE p."FactId" = f."Id" AND p."DeletedAt" IS NULL AND p."PersonId" = cp.person_a)
                  AND EXISTS (SELECT 1 FROM "FactParticipants" p WHERE p."FactId" = f."Id" AND p."DeletedAt" IS NULL AND p."PersonId" = cp.person_b);

                -- A pair's marriage fact is the one of those with the lowest order, then the earliest ID.
                UPDATE couple_pairs cp
                SET fact_id = (SELECT pm.fact_id FROM pair_marriages pm
                               WHERE pm.person_a = cp.person_a AND pm.person_b = cp.person_b
                               ORDER BY pm.fact_order, pm.fact_id
                               LIMIT 1);

                -- A pair with no marriage fact gets one, undated and unsourced, with both people as spouses.
                -- Its order is one above the highest order of the live marriage facts either person takes part in.
                DO $$
                DECLARE
                    pair record;
                    new_fact uuid;
                BEGIN
                    FOR pair IN SELECT * FROM couple_pairs WHERE fact_id IS NULL ORDER BY first_created, person_a, person_b LOOP
                        new_fact := gen_random_uuid();
                        INSERT INTO "Facts" ("Id", "Type", "Calendar", "Order", "Version", "CreatedAt")
                        VALUES (new_fact, 'marriage', 'gregorian',
                            COALESCE((SELECT max(f."Order") + 1
                                      FROM "Facts" f
                                      WHERE f."Type" = 'marriage' AND f."DeletedAt" IS NULL
                                        AND EXISTS (SELECT 1 FROM "FactParticipants" p
                                                    WHERE p."FactId" = f."Id" AND p."DeletedAt" IS NULL
                                                      AND p."PersonId" IN (pair.person_a, pair.person_b))), 0),
                            1, pair.first_created);
                        INSERT INTO "FactParticipants" ("Id", "FactId", "PersonId", "Role", "Version", "CreatedAt")
                        VALUES (gen_random_uuid(), new_fact, pair.person_a, 'spouse', 1, pair.first_created),
                               (gen_random_uuid(), new_fact, pair.person_b, 'spouse', 1, pair.first_created);
                        UPDATE couple_pairs SET fact_id = new_fact, inserted = true
                        WHERE person_a = pair.person_a AND person_b = pair.person_b;
                    END LOOP;
                END
                $$;

                -- Each live link of a live couple goes to its pair's marriage fact, except one whose citation already
                -- cited a live marriage fact holding both people, that one or another, or whose citation has an
                -- earlier link to the same fact: that link is removed, so a record never cites a marriage fact
                -- other than the one it already states.
                -- The links that move take consecutive positions after the citation's last fact link.
                CREATE TEMP TABLE couple_moves AS
                SELECT ranked.link_id, ranked.fact_id, ranked.inserted,
                    COALESCE((SELECT max(x."Position") + 1 FROM "CitationLinks" x
                              WHERE x."CitationId" = ranked.citation_id AND x."FactId" IS NOT NULL), 0)
                        + row_number() OVER (PARTITION BY ranked.citation_id ORDER BY ranked."Position", ranked.link_id) - 1 AS new_position
                FROM (
                    SELECT l."Id" AS link_id, l."CitationId" AS citation_id, l."Position", cp.fact_id, cp.inserted,
                        row_number() OVER (PARTITION BY l."CitationId", cp.fact_id ORDER BY l."Position", l."Id") AS rank_in_target
                    FROM "CitationLinks" l
                    JOIN "Relationships" r ON r."Id" = l."RelationshipId"
                    JOIN couple_pairs cp ON cp.person_a = LEAST(r."FromPersonId", r."ToPersonId")
                                        AND cp.person_b = GREATEST(r."FromPersonId", r."ToPersonId")
                    WHERE r."Kind" = 'couple' AND r."DeletedAt" IS NULL AND l."DeletedAt" IS NULL
                      AND NOT EXISTS (SELECT 1 FROM "CitationLinks" x
                                      JOIN pair_marriages pm ON pm.fact_id = x."FactId"
                                      WHERE x."CitationId" = l."CitationId" AND x."DeletedAt" IS NULL
                                        AND pm.person_a = cp.person_a AND pm.person_b = cp.person_b)
                ) ranked
                WHERE ranked.rank_in_target = 1;

                UPDATE "CitationLinks" l
                SET "FactId" = m.fact_id, "RelationshipId" = NULL, "CreatedTarget" = m.inserted, "Position" = m.new_position
                FROM couple_moves m
                WHERE l."Id" = m.link_id;

                -- Every other link of a couple is removed: the duplicates, the deleted links and the links of deleted couples.
                DELETE FROM "CitationLinks"
                WHERE "RelationshipId" IN (SELECT "Id" FROM "Relationships" WHERE "Kind" = 'couple');

                -- The relationship links left in each citation close the gaps the couple links leave.
                UPDATE "CitationLinks" l
                SET "Position" = l."Position" - (SELECT count(*) FROM couple_links c
                                                 WHERE c.citation_id = l."CitationId" AND c.position < l."Position")
                WHERE l."RelationshipId" IS NOT NULL
                  AND EXISTS (SELECT 1 FROM couple_links c WHERE c.citation_id = l."CitationId" AND c.position < l."Position");

                DELETE FROM "Relationships" WHERE "Kind" = 'couple';

                DROP TABLE couple_moves;
                DROP TABLE pair_marriages;
                DROP TABLE couple_pairs;
                DROP TABLE couple_links;
                """);

            migrationBuilder.DropColumn(
                name: "Kind",
                table: "Relationships");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Kind",
                table: "Relationships",
                type: "character varying(512)",
                maxLength: 512,
                nullable: false,
                defaultValue: "parent_child");
        }
    }
}

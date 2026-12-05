using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kapwa.Core.Migrations
{
    /// <inheritdoc />
    public partial class MoveStateDatesToCitations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                -- A live citation with no date takes the date of the state facts it created, when they were all
                -- dated the same: the lowest order, then the earliest ID, supplies the date's other columns.
                CREATE TEMP TABLE state_dates AS
                SELECT c."Id" AS citation_id,
                    (array_agg(f."Id" ORDER BY f."Order", f."Id"))[1] AS fact_id,
                    array_agg(f."Id") AS fact_ids
                FROM "Citations" c
                JOIN "CitationLinks" l ON l."CitationId" = c."Id" AND l."DeletedAt" IS NULL AND l."CreatedTarget"
                JOIN "Facts" f ON f."Id" = l."FactId" AND f."DeletedAt" IS NULL
                    AND f."Type" IN ('legitimacy', 'residence', 'marital_status', 'occupation') AND f."Date" IS NOT NULL
                WHERE c."DeletedAt" IS NULL AND c."Date" IS NULL
                GROUP BY c."Id"
                HAVING count(DISTINCT f."Date") = 1;

                UPDATE "Citations" c
                SET "Date" = f."Date", "SortDate" = f."SortDate", "SortDateEnd" = f."SortDateEnd",
                    "DateQualifier" = f."DateQualifier", "Calendar" = f."Calendar", "DateAsWritten" = NULL
                FROM state_dates d
                JOIN "Facts" f ON f."Id" = d.fact_id
                WHERE c."Id" = d.citation_id;

                UPDATE "Facts"
                SET "DateAsWritten" = NULL, "Date" = NULL, "SortDate" = NULL, "SortDateEnd" = NULL, "DateQualifier" = NULL
                WHERE "Id" IN (SELECT unnest(fact_ids) FROM state_dates);

                DROP TABLE state_dates;

                -- Repeated states: the live undated state facts of one participant with the same type, value and place.
                -- The fact with the lowest order, then the earliest ID, is kept.
                CREATE TEMP TABLE state_groups AS
                SELECT f."Id" AS fact_id,
                    first_value(f."Id") OVER (
                        PARTITION BY p."PersonId", f."Type", f."Value", f."PlaceId",
                                     CASE WHEN f."PlaceId" IS NULL THEN f."PlaceAsWritten" END
                        ORDER BY f."Order", f."Id") AS kept_id
                FROM "Facts" f
                JOIN "FactParticipants" p ON p."FactId" = f."Id" AND p."DeletedAt" IS NULL
                WHERE f."DeletedAt" IS NULL AND f."Date" IS NULL AND f."DateAsWritten" IS NULL
                  AND f."Type" IN ('legitimacy', 'residence', 'marital_status', 'occupation')
                  AND (SELECT count(*) FROM "FactParticipants" x WHERE x."FactId" = f."Id" AND x."DeletedAt" IS NULL) = 1;

                DELETE FROM state_groups WHERE fact_id = kept_id;

                UPDATE "CitationLinks" l
                SET "FactId" = g.kept_id, "CreatedTarget" = false
                FROM state_groups g
                WHERE l."FactId" = g.fact_id;

                UPDATE "Facts" k
                SET "Notes" = (
                    SELECT string_agg(n.notes, E'\n\n' ORDER BY n.is_kept DESC, n."Order", n."Id")
                    FROM (
                        SELECT f."Id", f."Order", f."Notes" AS notes, (f."Id" = k."Id") AS is_kept
                        FROM "Facts" f
                        WHERE f."Id" = k."Id" OR f."Id" IN (SELECT g.fact_id FROM state_groups g WHERE g.kept_id = k."Id")
                    ) n
                    WHERE n.notes IS NOT NULL AND n.notes <> ''
                )
                WHERE k."Id" IN (SELECT kept_id FROM state_groups);

                UPDATE "FactParticipants"
                SET "DeletedAt" = now()
                WHERE "FactId" IN (SELECT fact_id FROM state_groups) AND "DeletedAt" IS NULL;

                UPDATE "Facts"
                SET "DeletedAt" = now()
                WHERE "Id" IN (SELECT fact_id FROM state_groups);

                DROP TABLE state_groups;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
        }
    }
}

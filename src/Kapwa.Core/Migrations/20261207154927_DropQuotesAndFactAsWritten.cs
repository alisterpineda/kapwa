using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kapwa.Core.Migrations
{
    /// <inheritdoc />
    public partial class DropQuotesAndFactAsWritten : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                -- The words a live citation link quoted, and its note, carry forward as lines of the notes of the fact or
                -- relationship it cites, one line per link, by record date, then citation, then position.
                CREATE TEMP TABLE link_lines AS
                SELECT l."FactId" AS fact_id, l."RelationshipId" AS relationship_id,
                    string_agg(
                        CASE WHEN NULLIF(l."Quote", '') IS NOT NULL
                            THEN 'Quoted in ' || s."Title" || COALESCE(', no. ' || NULLIF(c."EntryNumber", ''), '') || ': "' || l."Quote" || '"'
                                || COALESCE(' (' || NULLIF(l."Note", '') || ')', '')
                            ELSE 'Note on ' || s."Title" || COALESCE(', no. ' || NULLIF(c."EntryNumber", ''), '') || ': ' || l."Note"
                        END,
                        E'\n' ORDER BY c."SortDate" NULLS LAST, c."Id", l."Position") AS lines
                FROM "CitationLinks" l
                JOIN "Citations" c ON c."Id" = l."CitationId"
                JOIN "Sources" s ON s."Id" = c."SourceId"
                WHERE l."DeletedAt" IS NULL AND (NULLIF(l."Quote", '') IS NOT NULL OR NULLIF(l."Note", '') IS NOT NULL)
                GROUP BY l."FactId", l."RelationshipId";

                -- A fact's date and place as written come first, then the lines of its links, after a blank line below any notes it had.
                CREATE TEMP TABLE moved_notes AS
                SELECT 'fact' AS record_type, added."Id" AS id, added."Notes" AS before,
                    concat_ws(E'\n\n', NULLIF(added."Notes", ''), added.text) AS after
                FROM (
                    SELECT f."Id", f."Notes",
                        concat_ws(E'\n',
                            'Date as written: ' || NULLIF(f."DateAsWritten", ''),
                            'Place as written: ' || NULLIF(f."PlaceAsWritten", ''),
                            ll.lines) AS text
                    FROM "Facts" f
                    LEFT JOIN link_lines ll ON ll.fact_id = f."Id"
                ) added
                WHERE added.text <> ''
                UNION ALL
                SELECT 'relationship', r."Id", r."Notes", concat_ws(E'\n\n', NULLIF(r."Notes", ''), ll.lines)
                FROM "Relationships" r
                JOIN link_lines ll ON ll.relationship_id = r."Id";

                UPDATE "Facts" f
                SET "Notes" = m.after, "Version" = f."Version" + 1
                FROM moved_notes m
                WHERE m.record_type = 'fact' AND m.id = f."Id";

                UPDATE "Relationships" r
                SET "Notes" = m.after, "Version" = r."Version" + 1
                FROM moved_notes m
                WHERE m.record_type = 'relationship' AND m.id = r."Id";

                -- Each change is audited as made in the browser, with the web client's ID, so loading the citation again
                -- treats these notes as edited by hand and leaves them, instead of writing the bundle's notes over them.
                INSERT INTO "AuditEntries" ("Id", "ActorUserId", "ClientId", "ClientName", "Timestamp", "OperationType", "BatchId", "Sequence",
                    "RecordType", "RecordId", "VersionAfter", "Before", "After")
                SELECT gen_random_uuid(), '00000000-0000-0000-0000-000000000000', '00000000-0000-0000-0000-000000000000', 'migration', now(),
                    'Update', batch.id, (row_number() OVER (ORDER BY m.record_type, m.id))::int, m.record_type, m.id,
                    coalesce(f."Version", r."Version"), jsonb_build_object('notes', m.before), jsonb_build_object('notes', m.after)
                FROM moved_notes m
                CROSS JOIN (SELECT gen_random_uuid() AS id) batch
                LEFT JOIN "Facts" f ON m.record_type = 'fact' AND f."Id" = m.id
                LEFT JOIN "Relationships" r ON m.record_type = 'relationship' AND r."Id" = m.id;

                DROP TABLE moved_notes;
                DROP TABLE link_lines;
                """);

            migrationBuilder.DropColumn(
                name: "DateAsWritten",
                table: "Facts");

            migrationBuilder.DropColumn(
                name: "PlaceAsWritten",
                table: "Facts");

            migrationBuilder.DropColumn(
                name: "Note",
                table: "CitationLinks");

            migrationBuilder.DropColumn(
                name: "Quote",
                table: "CitationLinks");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "DateAsWritten",
                table: "Facts",
                type: "character varying(512)",
                maxLength: 512,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PlaceAsWritten",
                table: "Facts",
                type: "character varying(512)",
                maxLength: 512,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Note",
                table: "CitationLinks",
                type: "character varying(4000)",
                maxLength: 4000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Quote",
                table: "CitationLinks",
                type: "character varying(4000)",
                maxLength: 4000,
                nullable: true);
        }
    }
}

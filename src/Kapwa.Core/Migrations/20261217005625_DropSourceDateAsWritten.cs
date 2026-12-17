using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kapwa.Core.Migrations
{
    /// <inheritdoc />
    public partial class DropSourceDateAsWritten : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                -- A source's date as written carries forward as the last line of its notes, after a blank line below any notes it had.
                CREATE TEMP TABLE moved_dates AS
                SELECT s."Id" AS id, s."Notes" AS before, s."DateAsWritten" AS date_as_written,
                    concat_ws(E'\n\n', NULLIF(s."Notes", ''), 'Date as written: ' || s."DateAsWritten") AS after
                FROM "Sources" s
                WHERE NULLIF(btrim(s."DateAsWritten"), '') IS NOT NULL;

                UPDATE "Sources" s
                SET "Notes" = m.after, "Version" = s."Version" + 1
                FROM moved_dates m
                WHERE s."Id" = m.id;

                -- Each change is audited in one batch with client ID 'migration'.
                INSERT INTO "AuditEntries" ("Id", "ActorUserId", "ClientId", "Timestamp", "OperationType", "BatchId", "Sequence",
                    "RecordType", "RecordId", "VersionAfter", "Before", "After")
                SELECT gen_random_uuid(), '00000000-0000-0000-0000-000000000000', 'migration', now(), 'Update', batch.id,
                    (row_number() OVER (ORDER BY m.id))::int - 1, 'source', m.id, s."Version",
                    jsonb_build_object('notes', m.before, 'dateAsWritten', m.date_as_written),
                    jsonb_build_object('notes', m.after, 'dateAsWritten', NULL::text)
                FROM moved_dates m
                JOIN "Sources" s ON s."Id" = m.id
                CROSS JOIN (SELECT gen_random_uuid() AS id) batch;

                DROP TABLE moved_dates;
                """);

            migrationBuilder.DropColumn(
                name: "DateAsWritten",
                table: "Sources");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "DateAsWritten",
                table: "Sources",
                type: "character varying(512)",
                maxLength: 512,
                nullable: true);
        }
    }
}

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kapwa.Core.Migrations
{
    /// <inheritdoc />
    public partial class DropProvenRelationshipStatus : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                -- A relationship's status is now optional and proven is no longer one of its values: a proven relationship has none.
                CREATE TEMP TABLE cleared_statuses AS
                SELECT r."Id" AS id
                FROM "Relationships" r
                WHERE r."Status" = 'proven';

                UPDATE "Relationships" r
                SET "Status" = NULL, "Version" = r."Version" + 1
                FROM cleared_statuses c
                WHERE r."Id" = c.id;

                -- Each change is audited in one batch with client ID 'migration'.
                INSERT INTO "AuditEntries" ("Id", "ActorUserId", "ClientId", "Timestamp", "OperationType", "BatchId", "Sequence",
                    "RecordType", "RecordId", "VersionAfter", "Before", "After")
                SELECT gen_random_uuid(), '00000000-0000-0000-0000-000000000000', 'migration', now(), 'Update', batch.id,
                    (row_number() OVER (ORDER BY c.id))::int - 1, 'relationship', c.id, r."Version",
                    jsonb_build_object('status', 'proven'),
                    jsonb_build_object('status', NULL::text)
                FROM cleared_statuses c
                JOIN "Relationships" r ON r."Id" = c.id
                CROSS JOIN (SELECT gen_random_uuid() AS id) batch;

                DROP TABLE cleared_statuses;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""UPDATE "Relationships" SET "Status" = 'proven' WHERE "Status" IS NULL;""");
        }
    }
}

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kapwa.Core.Migrations
{
    /// <inheritdoc />
    public partial class DropPersonLivingStatus : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                -- Each live person stored as deceased with no own death or burial fact gets an undated death fact.
                -- A fact is a person's own unless the person is on it as a parent.
                CREATE TEMP TABLE migration_deaths (
                    seq serial PRIMARY KEY,
                    person_id uuid NOT NULL,
                    fact_id uuid NOT NULL,
                    participant_id uuid NOT NULL,
                    fact_order int NOT NULL
                );

                INSERT INTO migration_deaths (person_id, fact_id, participant_id, fact_order)
                SELECT p."Id", gen_random_uuid(), gen_random_uuid(),
                    COALESCE((
                        SELECT max(f."Order") + 1
                        FROM "Facts" f
                        JOIN "FactParticipants" fp ON fp."FactId" = f."Id"
                        WHERE fp."PersonId" = p."Id" AND fp."DeletedAt" IS NULL
                            AND f."Type" = 'death' AND f."DeletedAt" IS NULL), 0)
                FROM "Persons" p
                WHERE p."LivingStatus" = 'deceased' AND p."DeletedAt" IS NULL
                    AND NOT EXISTS (
                        SELECT 1
                        FROM "FactParticipants" fp
                        JOIN "Facts" f ON f."Id" = fp."FactId"
                        WHERE fp."PersonId" = p."Id" AND fp."DeletedAt" IS NULL AND fp."Role" <> 'parent'
                            AND f."DeletedAt" IS NULL AND f."Type" IN ('death', 'burial')
                            AND NOT EXISTS (
                                SELECT 1 FROM "FactParticipants" q
                                WHERE q."FactId" = fp."FactId" AND q."PersonId" = fp."PersonId"
                                    AND q."Role" = 'parent' AND q."DeletedAt" IS NULL))
                ORDER BY p."Id";

                INSERT INTO "Facts" ("Id", "Type", "Calendar", "Order", "Notes", "Version", "CreatedAt")
                SELECT d.fact_id, 'death', 'gregorian', d.fact_order,
                    'Added when the stored living status was removed: this person was marked deceased.', 1, now()
                FROM migration_deaths d;

                INSERT INTO "FactParticipants" ("Id", "FactId", "PersonId", "Role", "Version", "CreatedAt")
                SELECT d.participant_id, d.fact_id, d.person_id, 'subject', 1, now()
                FROM migration_deaths d;

                -- Each row the migration added is audited in one batch with client ID 'migration', as the app audits a created row:
                -- every column but the ID and version, under its camelCase name.
                INSERT INTO "AuditEntries" ("Id", "ActorUserId", "ClientId", "Timestamp", "OperationType", "BatchId", "Sequence",
                    "RecordType", "RecordId", "VersionAfter", "Before", "After")
                SELECT gen_random_uuid(), '00000000-0000-0000-0000-000000000000', 'migration', now(), 'Create', batch.id,
                    (d.seq - 1) * 2 + r.position, r.record_type, r.record_id, 1, NULL,
                    CASE r.record_type
                        WHEN 'fact' THEN jsonb_build_object(
                            'type', 'death', 'value', NULL::text, 'date', NULL::text, 'sortDate', NULL::date, 'sortDateEnd', NULL::date,
                            'dateQualifier', NULL::text, 'calendar', 'gregorian', 'placeId', NULL::uuid,
                            'notes', 'Added when the stored living status was removed: this person was marked deceased.',
                            'order', d.fact_order, 'createdAt', now(), 'deletedAt', NULL::timestamptz)
                        ELSE jsonb_build_object(
                            'factId', d.fact_id, 'personId', d.person_id, 'role', 'subject', 'roleAsWritten', NULL::text,
                            'createdAt', now(), 'deletedAt', NULL::timestamptz)
                    END
                FROM migration_deaths d
                CROSS JOIN (SELECT gen_random_uuid() AS id) batch
                CROSS JOIN LATERAL (VALUES (0, 'fact', d.fact_id), (1, 'fact_participant', d.participant_id)) AS r(position, record_type, record_id)
                ORDER BY d.seq, r.position;

                DROP TABLE migration_deaths;
                """);

            migrationBuilder.DropColumn(
                name: "LivingStatus",
                table: "Persons");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "LivingStatus",
                table: "Persons",
                type: "character varying(512)",
                maxLength: 512,
                nullable: false,
                defaultValue: "unknown");
        }
    }
}

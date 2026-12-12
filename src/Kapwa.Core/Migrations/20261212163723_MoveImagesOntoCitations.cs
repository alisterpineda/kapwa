using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kapwa.Core.Migrations
{
    /// <inheritdoc />
    public partial class MoveImagesOntoCitations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "CitationId",
                table: "Media",
                type: "uuid",
                nullable: true);

            migrationBuilder.DropCheckConstraint(
                name: "CK_Media_OneOwner",
                table: "Media");

            migrationBuilder.DropIndex(
                name: "IX_Media_CitationHoldingId_Sha256",
                table: "Media");

            migrationBuilder.Sql(
                """
                -- Every citation image is on the citation of the copy it names.
                UPDATE "Media" m
                SET "CitationId" = ch."CitationId"
                FROM "CitationHoldings" ch
                WHERE ch."Id" = m."CitationHoldingId";

                CREATE TEMP TABLE migration_audit (
                    seq serial PRIMARY KEY,
                    operation_type text NOT NULL,
                    record_type text NOT NULL,
                    record_id uuid NOT NULL,
                    version_after int NOT NULL,
                    before_json jsonb,
                    after_json jsonb NOT NULL
                );

                -- Where a citation holds the same live bytes on two copies, the oldest image stays.
                CREATE TEMP TABLE image_duplicates AS
                SELECT ranked.media_id, ranked.kept_id
                FROM (
                    SELECT m."Id" AS media_id,
                        first_value(m."Id") OVER (PARTITION BY m."CitationId", m."Sha256" ORDER BY m."CreatedAt", m."Id") AS kept_id
                    FROM "Media" m
                    WHERE m."CitationId" IS NOT NULL AND m."DeletedAt" IS NULL
                ) ranked
                WHERE ranked.media_id <> ranked.kept_id;

                -- A person's portrait on a duplicate moves to the image that stays.
                WITH moved AS (
                    UPDATE "Persons" p
                    SET "PortraitMediaId" = d.kept_id,
                        "Version" = p."Version" + 1
                    FROM image_duplicates d
                    WHERE p."PortraitMediaId" = d.media_id
                    RETURNING p."Id" AS id, p."Version" AS version_after, d.media_id AS old_media_id, d.kept_id AS new_media_id
                )
                INSERT INTO migration_audit (operation_type, record_type, record_id, version_after, before_json, after_json)
                SELECT 'Update', 'person', id, version_after,
                    jsonb_build_object('portraitMediaId', old_media_id),
                    jsonb_build_object('portraitMediaId', new_media_id)
                FROM moved
                ORDER BY id;

                WITH deleted AS (
                    UPDATE "Media" m
                    SET "DeletedAt" = now(),
                        "Version" = m."Version" + 1
                    FROM image_duplicates d
                    WHERE d.media_id = m."Id"
                    RETURNING m."Id" AS id, m."Version" AS version_after, m."DeletedAt" AS deleted_at
                )
                INSERT INTO migration_audit (operation_type, record_type, record_id, version_after, before_json, after_json)
                SELECT 'Delete', 'media', id, version_after,
                    jsonb_build_object('deletedAt', NULL),
                    jsonb_build_object('deletedAt', deleted_at)
                FROM deleted
                ORDER BY id;

                -- A live image on a copy already removed keeps its citation and names no copy.
                WITH cleared AS (
                    UPDATE "Media" m
                    SET "CitationHoldingId" = NULL,
                        "Version" = m."Version" + 1
                    FROM "CitationHoldings" ch
                    WHERE ch."Id" = m."CitationHoldingId"
                      AND ch."DeletedAt" IS NOT NULL
                      AND m."DeletedAt" IS NULL
                    RETURNING m."Id" AS id, m."Version" AS version_after, ch."Id" AS old_copy_id
                )
                INSERT INTO migration_audit (operation_type, record_type, record_id, version_after, before_json, after_json)
                SELECT 'Update', 'media', id, version_after,
                    jsonb_build_object('citationHoldingId', old_copy_id),
                    jsonb_build_object('citationHoldingId', NULL)
                FROM cleared
                ORDER BY id;

                -- Each row the migration changed is audited in one batch with client ID 'migration'.
                INSERT INTO "AuditEntries" ("Id", "ActorUserId", "ClientId", "Timestamp", "OperationType", "BatchId", "Sequence",
                    "RecordType", "RecordId", "VersionAfter", "Before", "After")
                SELECT gen_random_uuid(), '00000000-0000-0000-0000-000000000000', 'migration', now(),
                    a.operation_type, batch.id, a.seq, a.record_type, a.record_id, a.version_after, a.before_json, a.after_json
                FROM migration_audit a
                CROSS JOIN (SELECT gen_random_uuid() AS id) batch
                ORDER BY a.seq;

                DROP TABLE image_duplicates;
                DROP TABLE migration_audit;
                """);

            migrationBuilder.CreateIndex(
                name: "IX_Media_CitationId",
                table: "Media",
                column: "CitationId");

            migrationBuilder.CreateIndex(
                name: "IX_Media_CitationId_Sha256",
                table: "Media",
                columns: new[] { "CitationId", "Sha256" },
                unique: true,
                filter: "\"DeletedAt\" IS NULL AND \"CitationId\" IS NOT NULL");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Media_CopyOnCitation",
                table: "Media",
                sql: "\"CitationHoldingId\" IS NULL OR \"CitationId\" IS NOT NULL");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Media_OneOwner",
                table: "Media",
                sql: "(\"CitationId\" IS NULL) <> (\"HoldingId\" IS NULL)");

            migrationBuilder.AddForeignKey(
                name: "FK_Media_Citations_CitationId",
                table: "Media",
                column: "CitationId",
                principalTable: "Citations",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM "Media" WHERE "CitationId" IS NOT NULL AND "CitationHoldingId" IS NULL) THEN
                        RAISE EXCEPTION 'Cannot roll back: a citation image names no copy, and the earlier schema cannot hold one.';
                    END IF;
                END
                $$;
                """);

            migrationBuilder.DropForeignKey(
                name: "FK_Media_Citations_CitationId",
                table: "Media");

            migrationBuilder.DropIndex(
                name: "IX_Media_CitationId",
                table: "Media");

            migrationBuilder.DropIndex(
                name: "IX_Media_CitationId_Sha256",
                table: "Media");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Media_CopyOnCitation",
                table: "Media");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Media_OneOwner",
                table: "Media");

            migrationBuilder.DropColumn(
                name: "CitationId",
                table: "Media");

            migrationBuilder.CreateIndex(
                name: "IX_Media_CitationHoldingId_Sha256",
                table: "Media",
                columns: new[] { "CitationHoldingId", "Sha256" },
                unique: true,
                filter: "\"DeletedAt\" IS NULL");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Media_OneOwner",
                table: "Media",
                sql: "(\"CitationHoldingId\" IS NULL) <> (\"HoldingId\" IS NULL)");
        }
    }
}

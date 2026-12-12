using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kapwa.Core.Migrations
{
    /// <inheritdoc />
    public partial class MoveFilesOntoSources : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "SourceId",
                table: "Media",
                type: "uuid",
                nullable: true);

            migrationBuilder.DropCheckConstraint(
                name: "CK_Media_OneOwner",
                table: "Media");

            migrationBuilder.DropIndex(
                name: "IX_Media_HoldingId_Sha256",
                table: "Media");

            migrationBuilder.CreateTable(
                name: "SourceFileHoldings",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    MediaId = table.Column<Guid>(type: "uuid", nullable: false),
                    HoldingId = table.Column<Guid>(type: "uuid", nullable: false),
                    Version = table.Column<int>(type: "integer", nullable: false, defaultValue: 1),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    DeletedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SourceFileHoldings", x => x.Id);
                });

            migrationBuilder.Sql(
                """
                -- Every holding file is on the source of its holding, and lists that holding.
                UPDATE "Media" m
                SET "SourceId" = h."SourceId"
                FROM "Holdings" h
                WHERE h."Id" = m."HoldingId";

                INSERT INTO "SourceFileHoldings" ("Id", "MediaId", "HoldingId", "Version", "CreatedAt", "DeletedAt")
                SELECT gen_random_uuid(), m."Id", m."HoldingId", 1, m."CreatedAt", m."DeletedAt"
                FROM "Media" m
                WHERE m."HoldingId" IS NOT NULL;

                CREATE TEMP TABLE migration_audit (
                    seq serial PRIMARY KEY,
                    operation_type text NOT NULL,
                    record_type text NOT NULL,
                    record_id uuid NOT NULL,
                    version_after int NOT NULL,
                    before_json jsonb,
                    after_json jsonb NOT NULL
                );

                -- Where a source holds the same live bytes on two holdings, the oldest file stays.
                CREATE TEMP TABLE file_duplicates AS
                SELECT ranked.media_id, ranked.kept_id, ranked.holding_id
                FROM (
                    SELECT m."Id" AS media_id, m."HoldingId" AS holding_id,
                        first_value(m."Id") OVER (PARTITION BY m."SourceId", m."Sha256" ORDER BY m."CreatedAt", m."Id") AS kept_id
                    FROM "Media" m
                    WHERE m."SourceId" IS NOT NULL AND m."DeletedAt" IS NULL
                ) ranked
                WHERE ranked.media_id <> ranked.kept_id;

                -- The file that stays lists each holding its duplicates were on.
                WITH added AS (
                    INSERT INTO "SourceFileHoldings" ("Id", "MediaId", "HoldingId", "Version", "CreatedAt", "DeletedAt")
                    SELECT gen_random_uuid(), d.kept_id, d.holding_id, 1, now(), NULL
                    FROM (SELECT DISTINCT kept_id, holding_id FROM file_duplicates) d
                    WHERE NOT EXISTS (
                        SELECT 1 FROM "SourceFileHoldings" l
                        WHERE l."MediaId" = d.kept_id AND l."HoldingId" = d.holding_id AND l."DeletedAt" IS NULL)
                    RETURNING "Id" AS id, "MediaId" AS media_id, "HoldingId" AS holding_id
                )
                INSERT INTO migration_audit (operation_type, record_type, record_id, version_after, before_json, after_json)
                SELECT 'Create', 'source_file_holding', id, 1, NULL,
                    jsonb_build_object('mediaId', media_id, 'holdingId', holding_id)
                FROM added
                ORDER BY id;

                WITH deleted AS (
                    UPDATE "SourceFileHoldings" l
                    SET "DeletedAt" = now(),
                        "Version" = l."Version" + 1
                    FROM file_duplicates d
                    WHERE l."MediaId" = d.media_id AND l."DeletedAt" IS NULL
                    RETURNING l."Id" AS id, l."Version" AS version_after, l."DeletedAt" AS deleted_at
                )
                INSERT INTO migration_audit (operation_type, record_type, record_id, version_after, before_json, after_json)
                SELECT 'Delete', 'source_file_holding', id, version_after,
                    jsonb_build_object('deletedAt', NULL),
                    jsonb_build_object('deletedAt', deleted_at)
                FROM deleted
                ORDER BY id;

                WITH deleted AS (
                    UPDATE "Media" m
                    SET "DeletedAt" = now(),
                        "Version" = m."Version" + 1
                    FROM file_duplicates d
                    WHERE d.media_id = m."Id"
                    RETURNING m."Id" AS id, m."Version" AS version_after, m."DeletedAt" AS deleted_at
                )
                INSERT INTO migration_audit (operation_type, record_type, record_id, version_after, before_json, after_json)
                SELECT 'Delete', 'media', id, version_after,
                    jsonb_build_object('deletedAt', NULL),
                    jsonb_build_object('deletedAt', deleted_at)
                FROM deleted
                ORDER BY id;

                -- Each row the migration changed is audited in one batch with client ID 'migration'.
                INSERT INTO "AuditEntries" ("Id", "ActorUserId", "ClientId", "Timestamp", "OperationType", "BatchId", "Sequence",
                    "RecordType", "RecordId", "VersionAfter", "Before", "After")
                SELECT gen_random_uuid(), '00000000-0000-0000-0000-000000000000', 'migration', now(),
                    a.operation_type, batch.id, a.seq, a.record_type, a.record_id, a.version_after, a.before_json, a.after_json
                FROM migration_audit a
                CROSS JOIN (SELECT gen_random_uuid() AS id) batch
                ORDER BY a.seq;

                DROP TABLE file_duplicates;
                DROP TABLE migration_audit;
                """);

            migrationBuilder.DropForeignKey(
                name: "FK_Media_Holdings_HoldingId",
                table: "Media");

            migrationBuilder.DropIndex(
                name: "IX_Media_HoldingId",
                table: "Media");

            migrationBuilder.DropColumn(
                name: "HoldingId",
                table: "Media");

            migrationBuilder.CreateIndex(
                name: "IX_Media_SourceId",
                table: "Media",
                column: "SourceId");

            migrationBuilder.CreateIndex(
                name: "IX_Media_SourceId_Sha256",
                table: "Media",
                columns: new[] { "SourceId", "Sha256" },
                unique: true,
                filter: "\"DeletedAt\" IS NULL AND \"SourceId\" IS NOT NULL");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Media_OneOwner",
                table: "Media",
                sql: "(\"CitationId\" IS NULL) <> (\"SourceId\" IS NULL)");

            migrationBuilder.CreateIndex(
                name: "IX_SourceFileHoldings_HoldingId",
                table: "SourceFileHoldings",
                column: "HoldingId");

            migrationBuilder.CreateIndex(
                name: "IX_SourceFileHoldings_MediaId_HoldingId",
                table: "SourceFileHoldings",
                columns: new[] { "MediaId", "HoldingId" },
                unique: true,
                filter: "\"DeletedAt\" IS NULL");

            migrationBuilder.AddForeignKey(
                name: "FK_Media_Sources_SourceId",
                table: "Media",
                column: "SourceId",
                principalTable: "Sources",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_SourceFileHoldings_Holdings_HoldingId",
                table: "SourceFileHoldings",
                column: "HoldingId",
                principalTable: "Holdings",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_SourceFileHoldings_Media_MediaId",
                table: "SourceFileHoldings",
                column: "MediaId",
                principalTable: "Media",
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
                    IF EXISTS (
                        SELECT 1 FROM "Media" m
                        WHERE m."SourceId" IS NOT NULL
                          AND (NOT EXISTS (SELECT 1 FROM "SourceFileHoldings" l WHERE l."MediaId" = m."Id")
                            OR (m."DeletedAt" IS NULL AND NOT EXISTS (
                                SELECT 1 FROM "SourceFileHoldings" l
                                JOIN "Holdings" h ON h."Id" = l."HoldingId"
                                WHERE l."MediaId" = m."Id" AND l."DeletedAt" IS NULL AND h."DeletedAt" IS NULL)))) THEN
                        RAISE EXCEPTION 'Cannot roll back: a source file lists no holding.';
                    END IF;

                    IF EXISTS (
                        SELECT 1 FROM "Media" m
                        WHERE m."SourceId" IS NOT NULL AND m."DeletedAt" IS NULL
                          AND (SELECT count(*) FROM "SourceFileHoldings" l
                               JOIN "Holdings" h ON h."Id" = l."HoldingId"
                               WHERE l."MediaId" = m."Id" AND l."DeletedAt" IS NULL AND h."DeletedAt" IS NULL) > 1) THEN
                        RAISE EXCEPTION 'Cannot roll back: a source file lists more than one holding.';
                    END IF;
                END
                $$;
                """);

            migrationBuilder.AddColumn<Guid>(
                name: "HoldingId",
                table: "Media",
                type: "uuid",
                nullable: true);

            migrationBuilder.Sql(
                """
                -- A live file takes its one live holding; a removed file takes the holding it was last listed on.
                UPDATE "Media" m
                SET "HoldingId" = pick."HoldingId"
                FROM (
                    SELECT DISTINCT ON (l."MediaId") l."MediaId", l."HoldingId"
                    FROM "SourceFileHoldings" l
                    JOIN "Media" f ON f."Id" = l."MediaId"
                    JOIN "Holdings" h ON h."Id" = l."HoldingId"
                    WHERE f."SourceId" IS NOT NULL
                      AND (f."DeletedAt" IS NOT NULL OR (l."DeletedAt" IS NULL AND h."DeletedAt" IS NULL))
                    ORDER BY l."MediaId", l."CreatedAt" DESC, l."Id" DESC
                ) pick
                WHERE pick."MediaId" = m."Id";
                """);

            migrationBuilder.DropForeignKey(
                name: "FK_Media_Sources_SourceId",
                table: "Media");

            migrationBuilder.DropTable(
                name: "SourceFileHoldings");

            migrationBuilder.DropIndex(
                name: "IX_Media_SourceId",
                table: "Media");

            migrationBuilder.DropIndex(
                name: "IX_Media_SourceId_Sha256",
                table: "Media");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Media_OneOwner",
                table: "Media");

            migrationBuilder.DropColumn(
                name: "SourceId",
                table: "Media");

            migrationBuilder.CreateIndex(
                name: "IX_Media_HoldingId",
                table: "Media",
                column: "HoldingId");

            migrationBuilder.CreateIndex(
                name: "IX_Media_HoldingId_Sha256",
                table: "Media",
                columns: new[] { "HoldingId", "Sha256" },
                unique: true,
                filter: "\"DeletedAt\" IS NULL AND \"HoldingId\" IS NOT NULL");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Media_OneOwner",
                table: "Media",
                sql: "(\"CitationId\" IS NULL) <> (\"HoldingId\" IS NULL)");

            migrationBuilder.AddForeignKey(
                name: "FK_Media_Holdings_HoldingId",
                table: "Media",
                column: "HoldingId",
                principalTable: "Holdings",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }
    }
}

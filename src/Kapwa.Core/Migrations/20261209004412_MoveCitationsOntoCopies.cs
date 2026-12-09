using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kapwa.Core.Migrations
{
    /// <inheritdoc />
    public partial class MoveCitationsOntoCopies : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                CREATE TEMP TABLE migration_audit (
                    seq serial PRIMARY KEY,
                    operation_type text NOT NULL,
                    record_type text NOT NULL,
                    record_id uuid NOT NULL,
                    version_after int NOT NULL,
                    before_json jsonb,
                    after_json jsonb NOT NULL
                );

                -- FamilySearch external ID per citation (live for live citations; live preferred over deleted for deleted citations).
                CREATE TEMP TABLE citation_fs_id AS
                SELECT DISTINCT ON (c."Id")
                    c."Id" AS citation_id,
                    NULLIF(btrim(e."Value"), '') AS fs_value
                FROM "Citations" c
                JOIN "ExternalIds" e
                    ON e."RecordType" = 'citation'
                   AND e."RecordId" = c."Id"
                   AND e."System" = 'familysearch'
                   AND (e."DeletedAt" IS NULL OR c."DeletedAt" IS NOT NULL)
                ORDER BY c."Id", (e."DeletedAt" IS NOT NULL), e."Id";

                -- Existing live FamilySearch copy URL per citation, if one was already created before this migration.
                CREATE TEMP TABLE existing_fs_url AS
                SELECT DISTINCT ON (ch."CitationId")
                    ch."CitationId" AS citation_id,
                    NULLIF(btrim(ch."Url"), '') AS url
                FROM "CitationHoldings" ch
                JOIN "Holdings" h ON h."Id" = ch."HoldingId" AND h."DeletedAt" IS NULL
                JOIN "Repositories" r ON r."Id" = h."RepositoryId" AND r."DeletedAt" IS NULL AND r."Name" = 'FamilySearch'
                WHERE ch."DeletedAt" IS NULL
                ORDER BY ch."CitationId", ch."Id";

                -- Compute each citation's locator, appended notes, and FamilySearch copy fields.
                CREATE TEMP TABLE citation_plan AS
                SELECT
                    c."Id" AS citation_id,
                    c."SourceId" AS source_id,
                    c."DeletedAt" AS deleted_at,
                    c."Locator" AS old_locator,
                    c."Notes" AS old_notes,
                    CASE
                        WHEN NULLIF(btrim(c."Locator"), '') IS NOT NULL THEN c."Locator"
                        ELSE left(NULLIF(concat_ws(', ',
                            'bk. ' || NULLIF(btrim(c."Book"), ''),
                            CASE
                                WHEN NULLIF(btrim(c."Folio"), '') IS NOT NULL THEN
                                    'f. ' || btrim(c."Folio") || CASE c."FolioSide"
                                        WHEN 'recto' THEN 'r'
                                        WHEN 'verso' THEN 'v'
                                        ELSE ''
                                    END
                                WHEN NULLIF(btrim(c."FolioSide"), '') IS NOT NULL THEN
                                    btrim(c."FolioSide")
                                ELSE NULL
                            END,
                            'no. ' || NULLIF(btrim(c."EntryNumber"), '')), ''), 512)
                    END AS new_locator,
                    CASE
                        WHEN added.lines IS NOT NULL THEN concat_ws(E'\n\n', NULLIF(c."Notes", ''), added.lines)
                        ELSE c."Notes"
                    END AS new_notes,
                    left(NULLIF(concat_ws(', ',
                        'film ' || NULLIF(btrim(c."Film"), ''),
                        'image ' || NULLIF(btrim(c."ImageNumber"), '')), ''), 512) AS copy_locator,
                    left(COALESCE(
                        urls.fs_url,
                        urls.legacy_url), 512) AS copy_url,
                    (
                        NULLIF(btrim(c."Film"), '') IS NOT NULL
                        OR NULLIF(btrim(c."ImageNumber"), '') IS NOT NULL
                        OR urls.legacy_url IS NOT NULL
                        OR ext.fs_value IS NOT NULL
                        OR EXISTS (SELECT 1 FROM "Media" m WHERE m."CitationId" = c."Id" AND m."CitationHoldingId" IS NULL)
                    ) AS needs_copy
                FROM "Citations" c
                LEFT JOIN citation_fs_id ext ON ext.citation_id = c."Id"
                LEFT JOIN existing_fs_url efu ON efu.citation_id = c."Id"
                LEFT JOIN LATERAL (
                    SELECT
                        'https://www.familysearch.org/ark:/61903/' || ext.fs_value AS fs_url,
                        NULLIF(btrim(c."Url"), '') AS legacy_url
                ) urls ON true
                LEFT JOIN LATERAL (
                    SELECT COALESCE(efu.url, urls.fs_url, urls.legacy_url) AS kept_url
                ) chosen ON true
                LEFT JOIN LATERAL (
                    SELECT NULLIF(concat_ws(E'\n',
                        CASE
                            WHEN urls.fs_url IS NOT NULL AND urls.fs_url IS DISTINCT FROM chosen.kept_url
                            THEN 'Link: ' || urls.fs_url
                            ELSE NULL
                        END,
                        CASE
                            WHEN urls.legacy_url IS NOT NULL
                             AND urls.legacy_url IS DISTINCT FROM chosen.kept_url
                             AND urls.legacy_url IS DISTINCT FROM urls.fs_url
                            THEN 'Link: ' || urls.legacy_url
                            ELSE NULL
                        END,
                        CASE
                            WHEN c."AccessDate" IS NOT NULL THEN 'Accessed: ' || to_char(c."AccessDate", 'YYYY-MM-DD')
                            ELSE NULL
                        END,
                        'Date as written: ' || NULLIF(btrim(c."DateAsWritten"), '')), '') AS lines
                ) added ON true;

                WITH updated AS (
                    UPDATE "Citations" c
                    SET "Locator" = p.new_locator,
                        "Notes" = p.new_notes,
                        "Version" = c."Version" + 1
                    FROM citation_plan p
                    WHERE p.citation_id = c."Id"
                      AND (p.new_locator IS DISTINCT FROM p.old_locator OR p.new_notes IS DISTINCT FROM p.old_notes)
                    RETURNING c."Id" AS id, c."Version" AS version_after, p.old_locator, p.old_notes, p.new_locator, p.new_notes
                )
                INSERT INTO migration_audit (operation_type, record_type, record_id, version_after, before_json, after_json)
                SELECT 'Update', 'citation', id, version_after,
                    jsonb_build_object('locator', old_locator, 'notes', old_notes),
                    jsonb_build_object('locator', new_locator, 'notes', new_notes)
                FROM updated
                ORDER BY id;

                -- Find or create the live FamilySearch repository when at least one citation needs a copy.
                CREATE TEMP TABLE fs_repo (id uuid NOT NULL);

                INSERT INTO fs_repo (id)
                SELECT "Id"
                FROM "Repositories"
                WHERE "Name" = 'FamilySearch' AND "DeletedAt" IS NULL
                ORDER BY "Id"
                LIMIT 1;

                WITH created AS (
                    INSERT INTO "Repositories" ("Id", "Name", "Notes", "Url", "SearchText", "CreatedAt", "Version")
                    SELECT gen_random_uuid(), 'FamilySearch', NULL, NULL, 'familysearch', now(), 1
                    WHERE EXISTS (SELECT 1 FROM citation_plan WHERE needs_copy)
                      AND NOT EXISTS (SELECT 1 FROM fs_repo)
                    RETURNING "Id" AS id
                ),
                recorded AS (
                    INSERT INTO fs_repo (id)
                    SELECT id FROM created
                    RETURNING id
                )
                INSERT INTO migration_audit (operation_type, record_type, record_id, version_after, before_json, after_json)
                SELECT 'Create', 'repository', id, 1, NULL,
                    jsonb_build_object('name', 'FamilySearch', 'notes', NULL, 'url', NULL)
                FROM recorded;

                -- Find or create a live FamilySearch holding for each source whose citations need a copy.
                CREATE TEMP TABLE fs_holdings (source_id uuid PRIMARY KEY, holding_id uuid NOT NULL);

                INSERT INTO fs_holdings (source_id, holding_id)
                SELECT DISTINCT ON (h."SourceId") h."SourceId", h."Id"
                FROM "Holdings" h
                JOIN fs_repo r ON r.id = h."RepositoryId"
                WHERE h."DeletedAt" IS NULL
                  AND h."SourceId" IN (SELECT DISTINCT source_id FROM citation_plan WHERE needs_copy)
                ORDER BY h."SourceId", h."Id";

                WITH missing_sources AS (
                    SELECT DISTINCT p.source_id, r.id AS repo_id
                    FROM citation_plan p
                    CROSS JOIN fs_repo r
                    WHERE p.needs_copy
                      AND NOT EXISTS (SELECT 1 FROM fs_holdings fh WHERE fh.source_id = p.source_id)
                ),
                created AS (
                    INSERT INTO "Holdings" ("Id", "SourceId", "RepositoryId", "Note", "Url", "CreatedAt", "Version")
                    SELECT gen_random_uuid(), ms.source_id, ms.repo_id, NULL, NULL, now(), 1
                    FROM missing_sources ms
                    ORDER BY ms.source_id
                    RETURNING "Id" AS id, "SourceId" AS source_id, "RepositoryId" AS repo_id
                ),
                recorded AS (
                    INSERT INTO fs_holdings (source_id, holding_id)
                    SELECT source_id, id FROM created
                    RETURNING source_id, holding_id
                )
                INSERT INTO migration_audit (operation_type, record_type, record_id, version_after, before_json, after_json)
                SELECT 'Create', 'holding', c.id, 1, NULL,
                    jsonb_build_object('sourceId', c.source_id, 'repositoryId', c.repo_id, 'note', NULL, 'url', NULL)
                FROM created c
                JOIN recorded r ON r.holding_id = c.id
                ORDER BY c.id;

                -- Reuse a live FamilySearch copy a citation already has, filling only its blank locator and url; otherwise create one.
                CREATE TEMP TABLE citation_copies (citation_id uuid PRIMARY KEY, copy_id uuid NOT NULL);

                CREATE TEMP TABLE existing_copies AS
                SELECT DISTINCT ON (p.citation_id)
                    p.citation_id,
                    ch."Id" AS copy_id,
                    ch."HoldingId" AS holding_id,
                    ch."Locator" AS old_locator,
                    ch."Url" AS old_url,
                    CASE WHEN NULLIF(btrim(ch."Locator"), '') IS NOT NULL THEN ch."Locator" ELSE p.copy_locator END AS new_locator,
                    CASE WHEN NULLIF(btrim(ch."Url"), '') IS NOT NULL THEN ch."Url" ELSE p.copy_url END AS new_url
                FROM citation_plan p
                JOIN fs_holdings fh ON fh.source_id = p.source_id
                JOIN "CitationHoldings" ch
                    ON ch."CitationId" = p.citation_id
                   AND ch."HoldingId" = fh.holding_id
                   AND ch."DeletedAt" IS NULL
                WHERE p.needs_copy
                ORDER BY p.citation_id, ch."Id";

                INSERT INTO citation_copies (citation_id, copy_id)
                SELECT citation_id, copy_id FROM existing_copies;

                WITH updated AS (
                    UPDATE "CitationHoldings" ch
                    SET "Locator" = ec.new_locator,
                        "Url" = ec.new_url,
                        "Version" = ch."Version" + 1
                    FROM existing_copies ec
                    WHERE ec.copy_id = ch."Id"
                      AND (ec.new_locator IS DISTINCT FROM ec.old_locator OR ec.new_url IS DISTINCT FROM ec.old_url)
                    RETURNING ch."Id" AS id, ch."CitationId" AS citation_id, ch."HoldingId" AS holding_id, ch."Version" AS version_after,
                        ec.old_locator, ec.old_url, ec.new_locator, ec.new_url
                )
                INSERT INTO migration_audit (operation_type, record_type, record_id, version_after, before_json, after_json)
                SELECT 'Update', 'citation_holding', id, version_after,
                    jsonb_build_object('citationId', citation_id, 'holdingId', holding_id, 'locator', old_locator, 'url', old_url),
                    jsonb_build_object('citationId', citation_id, 'holdingId', holding_id, 'locator', new_locator, 'url', new_url)
                FROM updated
                ORDER BY id;

                WITH created AS (
                    INSERT INTO "CitationHoldings" ("Id", "CitationId", "HoldingId", "Locator", "Url", "CreatedAt", "DeletedAt", "Version")
                    SELECT gen_random_uuid(), p.citation_id, fh.holding_id, p.copy_locator, p.copy_url, now(), p.deleted_at, 1
                    FROM citation_plan p
                    JOIN fs_holdings fh ON fh.source_id = p.source_id
                    WHERE p.needs_copy
                      AND NOT EXISTS (SELECT 1 FROM citation_copies cc WHERE cc.citation_id = p.citation_id)
                    ORDER BY p.citation_id
                    RETURNING "Id" AS id, "CitationId" AS citation_id, "HoldingId" AS holding_id, "Locator" AS locator, "Url" AS url
                ),
                recorded AS (
                    INSERT INTO citation_copies (citation_id, copy_id)
                    SELECT citation_id, id FROM created
                    RETURNING citation_id, copy_id
                )
                INSERT INTO migration_audit (operation_type, record_type, record_id, version_after, before_json, after_json)
                SELECT 'Create', 'citation_holding', c.id, 1, NULL,
                    jsonb_build_object('citationId', c.citation_id, 'holdingId', c.holding_id, 'locator', c.locator, 'url', c.url)
                FROM created c
                JOIN recorded r ON r.copy_id = c.id
                ORDER BY c.id;

                -- Move legacy media rows onto their citation's copy, soft-deleting any live legacy duplicate of an image already live on that copy.
                CREATE TEMP TABLE media_moves AS
                SELECT
                    m."Id" AS media_id,
                    cc.copy_id,
                    (
                        m."DeletedAt" IS NULL
                        AND (
                            EXISTS (
                                SELECT 1 FROM "Media" existing
                                WHERE existing."CitationHoldingId" = cc.copy_id
                                  AND existing."Sha256" = m."Sha256"
                                  AND existing."DeletedAt" IS NULL
                            )
                            OR row_number() OVER (PARTITION BY cc.copy_id, m."Sha256", (m."DeletedAt" IS NOT NULL) ORDER BY m."Id") > 1
                        )
                    ) AS duplicate_live
                FROM "Media" m
                JOIN citation_copies cc ON cc.citation_id = m."CitationId"
                WHERE m."CitationHoldingId" IS NULL;

                WITH moved AS (
                    UPDATE "Media" m
                    SET "CitationHoldingId" = mm.copy_id,
                        "DeletedAt" = CASE WHEN mm.duplicate_live THEN now() ELSE m."DeletedAt" END,
                        "Version" = m."Version" + 1
                    FROM media_moves mm
                    WHERE mm.media_id = m."Id"
                    RETURNING m."Id" AS id, m."CitationHoldingId" AS copy_id, m."DeletedAt" AS deleted_at, m."Version" AS version_after,
                        m."ContentType" AS content_type, m."ByteSize" AS byte_size, m."Sha256" AS sha256, mm.duplicate_live
                )
                INSERT INTO migration_audit (operation_type, record_type, record_id, version_after, before_json, after_json)
                SELECT
                    CASE WHEN duplicate_live THEN 'Delete' ELSE 'Update' END,
                    'media',
                    id,
                    version_after,
                    jsonb_build_object('citationHoldingId', NULL, 'contentType', content_type, 'byteSize', byte_size, 'sha256', sha256),
                    CASE
                        WHEN duplicate_live THEN jsonb_build_object('citationHoldingId', copy_id, 'deletedAt', deleted_at)
                        ELSE jsonb_build_object('citationHoldingId', copy_id, 'contentType', content_type, 'byteSize', byte_size, 'sha256', sha256)
                    END
                FROM moved
                ORDER BY id;

                -- Soft-delete live citation external IDs and audit each.
                WITH deleted AS (
                    UPDATE "ExternalIds" e
                    SET "DeletedAt" = now(),
                        "Version" = e."Version" + 1
                    WHERE e."RecordType" = 'citation' AND e."DeletedAt" IS NULL
                    RETURNING e."Id" AS id, e."RecordType" AS record_type, e."RecordId" AS record_id,
                        e."System" AS system, e."Value" AS value, e."DeletedAt" AS deleted_at, e."Version" AS version_after
                )
                INSERT INTO migration_audit (operation_type, record_type, record_id, version_after, before_json, after_json)
                SELECT 'Delete', 'external_id', id, version_after,
                    jsonb_build_object('recordType', record_type, 'recordId', record_id, 'system', system, 'value', value),
                    jsonb_build_object('deletedAt', deleted_at)
                FROM deleted
                ORDER BY id;

                -- Each row the migration wrote is audited with client name 'migration' and the web client's ID.
                INSERT INTO "AuditEntries" ("Id", "ActorUserId", "ClientId", "ClientName", "Timestamp", "OperationType", "BatchId", "Sequence",
                    "RecordType", "RecordId", "VersionAfter", "Before", "After")
                SELECT gen_random_uuid(), '00000000-0000-0000-0000-000000000000', '00000000-0000-0000-0000-000000000000', 'migration', now(),
                    a.operation_type, batch.id, a.seq, a.record_type, a.record_id, a.version_after, a.before_json, a.after_json
                FROM migration_audit a
                CROSS JOIN (SELECT gen_random_uuid() AS id) batch
                ORDER BY a.seq;

                DROP TABLE media_moves;
                DROP TABLE existing_copies;
                DROP TABLE citation_copies;
                DROP TABLE fs_holdings;
                DROP TABLE fs_repo;
                DROP TABLE citation_plan;
                DROP TABLE existing_fs_url;
                DROP TABLE citation_fs_id;
                DROP TABLE migration_audit;
                """);

            migrationBuilder.DropForeignKey(
                name: "FK_Media_Citations_CitationId",
                table: "Media");

            migrationBuilder.DropIndex(
                name: "IX_Media_CitationId",
                table: "Media");

            migrationBuilder.DropColumn(
                name: "CitationId",
                table: "Media");

            migrationBuilder.DropColumn(
                name: "AccessDate",
                table: "Citations");

            migrationBuilder.DropColumn(
                name: "Book",
                table: "Citations");

            migrationBuilder.DropColumn(
                name: "DateAsWritten",
                table: "Citations");

            migrationBuilder.DropColumn(
                name: "EntryNumber",
                table: "Citations");

            migrationBuilder.DropColumn(
                name: "Film",
                table: "Citations");

            migrationBuilder.DropColumn(
                name: "Folio",
                table: "Citations");

            migrationBuilder.DropColumn(
                name: "FolioSide",
                table: "Citations");

            migrationBuilder.DropColumn(
                name: "ImageNumber",
                table: "Citations");

            migrationBuilder.DropColumn(
                name: "Url",
                table: "Citations");

            migrationBuilder.AlterColumn<Guid>(
                name: "CitationHoldingId",
                table: "Media",
                type: "uuid",
                nullable: false,
                oldClrType: typeof(Guid),
                oldType: "uuid",
                oldNullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<Guid>(
                name: "CitationHoldingId",
                table: "Media",
                type: "uuid",
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "uuid");

            migrationBuilder.AddColumn<Guid>(
                name: "CitationId",
                table: "Media",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.AddColumn<DateOnly>(
                name: "AccessDate",
                table: "Citations",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Book",
                table: "Citations",
                type: "character varying(512)",
                maxLength: 512,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DateAsWritten",
                table: "Citations",
                type: "character varying(512)",
                maxLength: 512,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "EntryNumber",
                table: "Citations",
                type: "character varying(512)",
                maxLength: 512,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Film",
                table: "Citations",
                type: "character varying(512)",
                maxLength: 512,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Folio",
                table: "Citations",
                type: "character varying(512)",
                maxLength: 512,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "FolioSide",
                table: "Citations",
                type: "character varying(512)",
                maxLength: 512,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ImageNumber",
                table: "Citations",
                type: "character varying(512)",
                maxLength: 512,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Url",
                table: "Citations",
                type: "character varying(512)",
                maxLength: 512,
                nullable: true);

            migrationBuilder.Sql(
                """
                UPDATE "Media" m
                SET "CitationId" = ch."CitationId"
                FROM "CitationHoldings" ch
                WHERE ch."Id" = m."CitationHoldingId";
                """);

            migrationBuilder.CreateIndex(
                name: "IX_Media_CitationId",
                table: "Media",
                column: "CitationId");

            migrationBuilder.AddForeignKey(
                name: "FK_Media_Citations_CitationId",
                table: "Media",
                column: "CitationId",
                principalTable: "Citations",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }
    }
}

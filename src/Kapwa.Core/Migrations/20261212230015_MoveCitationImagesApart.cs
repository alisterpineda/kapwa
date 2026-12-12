using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kapwa.Core.Migrations
{
    /// <inheritdoc />
    public partial class MoveCitationImagesApart : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "CitationImages",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    CitationId = table.Column<Guid>(type: "uuid", nullable: false),
                    CitationHoldingId = table.Column<Guid>(type: "uuid", nullable: true),
                    FileName = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: true),
                    ContentType = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                    ByteSize = table.Column<long>(type: "bigint", nullable: false),
                    Sha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Caption = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true),
                    SearchText = table.Column<string>(type: "text", nullable: false),
                    Version = table.Column<int>(type: "integer", nullable: false, defaultValue: 1),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    DeletedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CitationImages", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CitationImages_CitationHoldings_CitationHoldingId",
                        column: x => x.CitationHoldingId,
                        principalTable: "CitationHoldings",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CitationImages_Citations_CitationId",
                        column: x => x.CitationId,
                        principalTable: "Citations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.Sql(
                """
                -- Every citation image keeps its ID, citation, copy, caption and file name in its own table.
                INSERT INTO "CitationImages" ("Id", "CitationId", "CitationHoldingId", "FileName", "ContentType", "ByteSize", "Sha256", "Caption", "SearchText", "Version", "CreatedAt", "DeletedAt")
                SELECT m."Id", m."CitationId", m."CitationHoldingId", m."FileName", m."ContentType", m."ByteSize", m."Sha256", m."Caption", m."SearchText", m."Version", m."CreatedAt", m."DeletedAt"
                FROM "Media" m
                WHERE m."CitationId" IS NOT NULL;

                -- The history of each moved image follows it.
                UPDATE "AuditEntries" a
                SET "RecordType" = 'citation_image'
                WHERE a."RecordType" = 'media'
                  AND a."RecordId" IN (SELECT m."Id" FROM "Media" m WHERE m."CitationId" IS NOT NULL);

                -- The photo goes, and nothing remains to revert to, so no audit rows are written for it.
                UPDATE "Persons" SET "PortraitMediaId" = NULL WHERE "PortraitMediaId" IS NOT NULL;

                DELETE FROM "Media" WHERE "CitationId" IS NOT NULL;
                """);

            migrationBuilder.DropForeignKey(
                name: "FK_Media_CitationHoldings_CitationHoldingId",
                table: "Media");

            migrationBuilder.DropForeignKey(
                name: "FK_Media_Citations_CitationId",
                table: "Media");

            migrationBuilder.DropForeignKey(
                name: "FK_Persons_Media_PortraitMediaId",
                table: "Persons");

            migrationBuilder.DropIndex(
                name: "IX_Persons_PortraitMediaId",
                table: "Persons");

            migrationBuilder.DropIndex(
                name: "IX_Media_CitationHoldingId",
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
                name: "PortraitMediaId",
                table: "Persons");

            migrationBuilder.DropColumn(
                name: "CitationHoldingId",
                table: "Media");

            migrationBuilder.DropColumn(
                name: "CitationId",
                table: "Media");

            migrationBuilder.AlterColumn<Guid>(
                name: "SourceId",
                table: "Media",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
                oldClrType: typeof(Guid),
                oldType: "uuid",
                oldNullable: true);

            // Every remaining file has its source, so the column keeps no placeholder default.
            migrationBuilder.Sql("ALTER TABLE \"Media\" ALTER COLUMN \"SourceId\" DROP DEFAULT;");

            migrationBuilder.CreateIndex(
                name: "IX_CitationImages_CitationHoldingId",
                table: "CitationImages",
                column: "CitationHoldingId");

            migrationBuilder.CreateIndex(
                name: "IX_CitationImages_CitationId",
                table: "CitationImages",
                column: "CitationId");

            migrationBuilder.CreateIndex(
                name: "IX_CitationImages_CitationId_Sha256",
                table: "CitationImages",
                columns: new[] { "CitationId", "Sha256" },
                unique: true,
                filter: "\"DeletedAt\" IS NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "PortraitMediaId",
                table: "Persons",
                type: "uuid",
                nullable: true);

            migrationBuilder.AlterColumn<Guid>(
                name: "SourceId",
                table: "Media",
                type: "uuid",
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "uuid");

            migrationBuilder.Sql("ALTER TABLE \"Media\" ALTER COLUMN \"SourceId\" DROP DEFAULT;");

            migrationBuilder.AddColumn<Guid>(
                name: "CitationHoldingId",
                table: "Media",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "CitationId",
                table: "Media",
                type: "uuid",
                nullable: true);

            migrationBuilder.Sql(
                """
                INSERT INTO "Media" ("Id", "CitationId", "CitationHoldingId", "FileName", "ContentType", "ByteSize", "Sha256", "Caption", "SearchText", "Version", "CreatedAt", "DeletedAt")
                SELECT i."Id", i."CitationId", i."CitationHoldingId", i."FileName", i."ContentType", i."ByteSize", i."Sha256", i."Caption", i."SearchText", i."Version", i."CreatedAt", i."DeletedAt"
                FROM "CitationImages" i;

                UPDATE "AuditEntries" a
                SET "RecordType" = 'media'
                WHERE a."RecordType" = 'citation_image';
                """);

            migrationBuilder.DropTable(
                name: "CitationImages");

            migrationBuilder.CreateIndex(
                name: "IX_Persons_PortraitMediaId",
                table: "Persons",
                column: "PortraitMediaId");

            migrationBuilder.CreateIndex(
                name: "IX_Media_CitationHoldingId",
                table: "Media",
                column: "CitationHoldingId");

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
                sql: "(\"CitationId\" IS NULL) <> (\"SourceId\" IS NULL)");

            migrationBuilder.AddForeignKey(
                name: "FK_Media_CitationHoldings_CitationHoldingId",
                table: "Media",
                column: "CitationHoldingId",
                principalTable: "CitationHoldings",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_Media_Citations_CitationId",
                table: "Media",
                column: "CitationId",
                principalTable: "Citations",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_Persons_Media_PortraitMediaId",
                table: "Persons",
                column: "PortraitMediaId",
                principalTable: "Media",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }
    }
}

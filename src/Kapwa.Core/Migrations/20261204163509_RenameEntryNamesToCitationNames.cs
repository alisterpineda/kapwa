using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kapwa.Core.Migrations
{
    /// <inheritdoc />
    public partial class RenameEntryNamesToCitationNames : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.RenameTable(
                name: "EntryNames",
                newName: "CitationNames");

            migrationBuilder.Sql("""ALTER TABLE "CitationNames" RENAME CONSTRAINT "PK_EntryNames" TO "PK_CitationNames";""");
            migrationBuilder.Sql("""ALTER TABLE "CitationNames" RENAME CONSTRAINT "FK_EntryNames_Citations_CitationId" TO "FK_CitationNames_Citations_CitationId";""");
            migrationBuilder.Sql("""ALTER TABLE "CitationNames" RENAME CONSTRAINT "FK_EntryNames_Persons_PersonId" TO "FK_CitationNames_Persons_PersonId";""");

            migrationBuilder.RenameIndex(
                name: "IX_EntryNames_CitationId",
                table: "CitationNames",
                newName: "IX_CitationNames_CitationId");

            migrationBuilder.RenameIndex(
                name: "IX_EntryNames_PersonId",
                table: "CitationNames",
                newName: "IX_CitationNames_PersonId");

            migrationBuilder.Sql("""UPDATE "AuditEntries" SET "RecordType" = 'citation_name' WHERE "RecordType" = 'entry_name';""");
            migrationBuilder.Sql(RewriteStoredRecordType("entry_name", "citation_name"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(RewriteStoredRecordType("citation_name", "entry_name"));
            migrationBuilder.Sql("""UPDATE "AuditEntries" SET "RecordType" = 'entry_name' WHERE "RecordType" = 'citation_name';""");

            migrationBuilder.RenameIndex(
                name: "IX_CitationNames_PersonId",
                table: "CitationNames",
                newName: "IX_EntryNames_PersonId");

            migrationBuilder.RenameIndex(
                name: "IX_CitationNames_CitationId",
                table: "CitationNames",
                newName: "IX_EntryNames_CitationId");

            migrationBuilder.Sql("""ALTER TABLE "CitationNames" RENAME CONSTRAINT "FK_CitationNames_Persons_PersonId" TO "FK_EntryNames_Persons_PersonId";""");
            migrationBuilder.Sql("""ALTER TABLE "CitationNames" RENAME CONSTRAINT "FK_CitationNames_Citations_CitationId" TO "FK_EntryNames_Citations_CitationId";""");
            migrationBuilder.Sql("""ALTER TABLE "CitationNames" RENAME CONSTRAINT "PK_CitationNames" TO "PK_EntryNames";""");

            migrationBuilder.RenameTable(
                name: "CitationNames",
                newName: "EntryNames");
        }

        // A stored batch result is {"BatchId":..,"Results":[{"Ref":..,"RecordType":..,"RecordId":..,"Version":..}]};
        // only each result's RecordType is rewritten, never a Ref that happens to read the same.
        private static string RewriteStoredRecordType(string from, string to) =>
            $$"""
            UPDATE "IdempotencyRecords"
            SET "Response" = jsonb_set(
                "Response",
                '{Results}',
                (
                    SELECT jsonb_agg(
                        CASE WHEN result->>'RecordType' = '{{from}}'
                            THEN jsonb_set(result, '{RecordType}', '"{{to}}"')
                            ELSE result END
                        ORDER BY position)
                    FROM jsonb_array_elements("Response"->'Results') WITH ORDINALITY AS results(result, position)
                ))
            WHERE "Response"->'Results' @> '[{"RecordType": "{{from}}"}]';
            """;
    }
}

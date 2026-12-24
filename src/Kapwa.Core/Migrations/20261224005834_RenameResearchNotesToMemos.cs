using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kapwa.Core.Migrations
{
    /// <inheritdoc />
    public partial class RenameResearchNotesToMemos : Migration
    {
        // The columns of a link that point at another table, and the table each points at once the memos are renamed.
        private static readonly (string Column, string Table)[] Targets =
        [
            ("PersonId", "Persons"),
            ("FactId", "Facts"),
            ("RelationshipId", "Relationships"),
            ("CitationId", "Citations"),
            ("SourceId", "Sources"),
            ("RepositoryId", "Repositories"),
        ];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder) =>
            Rename(
                migrationBuilder,
                new("ResearchNotes", "ResearchNoteLinks", "NoteId", "LinkedNoteId", "research_note", "note_about_living"),
                new("Memos", "MemoLinks", "MemoId", "LinkedMemoId", "memo", "memo_about_living"));

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder) =>
            Rename(
                migrationBuilder,
                new("Memos", "MemoLinks", "MemoId", "LinkedMemoId", "memo", "memo_about_living"),
                new("ResearchNotes", "ResearchNoteLinks", "NoteId", "LinkedNoteId", "research_note", "note_about_living"));

        // Renames the tables where they stand, so every row is kept. Postgres carries the new column names into the checks
        // and the index filters itself, but keeps the names of keys, checks and indexes, which are renamed here.
        private static void Rename(MigrationBuilder migrationBuilder, Names from, Names to)
        {
            migrationBuilder.RenameTable(name: from.Table, newName: to.Table);
            migrationBuilder.RenameTable(name: from.Links, newName: to.Links);
            migrationBuilder.RenameColumn(name: from.Id, table: to.Links, newName: to.Id);
            migrationBuilder.RenameColumn(name: from.LinkedId, table: to.Links, newName: to.LinkedId);

            RenameConstraint(to.Table, $"PK_{from.Table}", $"PK_{to.Table}");
            RenameConstraint(to.Links, $"PK_{from.Links}", $"PK_{to.Links}");
            foreach (string check in new[] { "OneTarget", "NumberedCitation", "NotItself" })
            {
                RenameConstraint(to.Links, $"CK_{from.Links}_{check}", $"CK_{to.Links}_{check}");
            }

            RenameConstraint(to.Links, $"FK_{from.Links}_{from.Table}_{from.Id}", $"FK_{to.Links}_{to.Table}_{to.Id}");
            RenameConstraint(to.Links, $"FK_{from.Links}_{from.Table}_{from.LinkedId}", $"FK_{to.Links}_{to.Table}_{to.LinkedId}");
            RenameIndex(from.Id, to.Id);
            RenameIndex(from.LinkedId, to.LinkedId);
            RenameIndex($"{from.Id}_{from.LinkedId}", $"{to.Id}_{to.LinkedId}");
            RenameIndex($"{from.Id}_Number", $"{to.Id}_Number");
            foreach ((string column, string table) in Targets)
            {
                RenameConstraint(to.Links, $"FK_{from.Links}_{table}_{column}", $"FK_{to.Links}_{table}_{column}");
                RenameIndex(column, column);
                RenameIndex($"{from.Id}_{column}", $"{to.Id}_{column}");
            }

            // The audit rows name the record type, and hold each column under its camelCase name.
            foreach (string values in new[] { "Before", "After" })
            {
                migrationBuilder.Sql($"""
                    UPDATE "AuditEntries"
                    SET "{values}" = ("{values}" - '{Camel(from.Id)}' - '{Camel(from.LinkedId)}') || jsonb_build_object(
                        '{Camel(to.Id)}', "{values}" -> '{Camel(from.Id)}', '{Camel(to.LinkedId)}', "{values}" -> '{Camel(from.LinkedId)}')
                    WHERE "RecordType" = '{from.RecordType}_link' AND "{values}" IS NOT NULL;
                    """);
                migrationBuilder.Sql($"""
                    UPDATE "AuditEntries"
                    SET "{values}" = "{values}" || jsonb_build_object(
                        'kind', '{to.IssueKind}', 'key', replace("{values}" ->> 'key', '{from.IssueKind}:', '{to.IssueKind}:'))
                    WHERE "RecordType" = 'dismissed_issue' AND "{values}" ->> 'kind' = '{from.IssueKind}';
                    """);
            }

            migrationBuilder.Sql($"""
                UPDATE "AuditEntries" SET "RecordType" = '{to.RecordType}' WHERE "RecordType" = '{from.RecordType}';
                UPDATE "AuditEntries" SET "RecordType" = '{to.RecordType}_link' WHERE "RecordType" = '{from.RecordType}_link';
                """);

            // A dismissal is the user's own and is kept. The stored issues are derived, and the check at startup finds them again.
            migrationBuilder.Sql($"""
                UPDATE "DismissedIssues"
                SET "Kind" = '{to.IssueKind}', "Key" = replace("Key", '{from.IssueKind}:', '{to.IssueKind}:')
                WHERE "Kind" = '{from.IssueKind}';
                DELETE FROM "Issues";
                """);

            void RenameConstraint(string table, string name, string newName) =>
                migrationBuilder.Sql($"""ALTER TABLE "{table}" RENAME CONSTRAINT "{name}" TO "{newName}";""");

            void RenameIndex(string columns, string newColumns) =>
                migrationBuilder.RenameIndex(name: $"IX_{from.Links}_{columns}", table: to.Links, newName: $"IX_{to.Links}_{newColumns}");
        }

        private static string Camel(string name) => char.ToLowerInvariant(name[0]) + name[1..];

        private sealed record Names(string Table, string Links, string Id, string LinkedId, string RecordType, string IssueKind);
    }
}

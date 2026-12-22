using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kapwa.Core.Migrations
{
    /// <inheritdoc />
    public partial class AddResearchNotes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ResearchNotes",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Title = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                    Text = table.Column<string>(type: "text", nullable: true),
                    State = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    Date = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: true),
                    SortDate = table.Column<DateOnly>(type: "date", nullable: true),
                    SortDateEnd = table.Column<DateOnly>(type: "date", nullable: true),
                    DateQualifier = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: true),
                    Calendar = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false, defaultValue: "gregorian"),
                    SearchText = table.Column<string>(type: "text", nullable: false),
                    Version = table.Column<int>(type: "integer", nullable: false, defaultValue: 1),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    DeletedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ResearchNotes", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "ResearchNoteLinks",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    NoteId = table.Column<Guid>(type: "uuid", nullable: false),
                    Number = table.Column<int>(type: "integer", nullable: true),
                    PersonId = table.Column<Guid>(type: "uuid", nullable: true),
                    FactId = table.Column<Guid>(type: "uuid", nullable: true),
                    RelationshipId = table.Column<Guid>(type: "uuid", nullable: true),
                    CitationId = table.Column<Guid>(type: "uuid", nullable: true),
                    SourceId = table.Column<Guid>(type: "uuid", nullable: true),
                    RepositoryId = table.Column<Guid>(type: "uuid", nullable: true),
                    LinkedNoteId = table.Column<Guid>(type: "uuid", nullable: true),
                    Version = table.Column<int>(type: "integer", nullable: false, defaultValue: 1),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    DeletedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ResearchNoteLinks", x => x.Id);
                    table.CheckConstraint("CK_ResearchNoteLinks_NotItself", "\"LinkedNoteId\" <> \"NoteId\"");
                    table.CheckConstraint("CK_ResearchNoteLinks_NumberedCitation", "(\"Number\" IS NULL) = (\"CitationId\" IS NULL)");
                    table.CheckConstraint("CK_ResearchNoteLinks_OneTarget", "(CASE WHEN \"PersonId\" IS NULL THEN 0 ELSE 1 END) + (CASE WHEN \"FactId\" IS NULL THEN 0 ELSE 1 END) + (CASE WHEN \"RelationshipId\" IS NULL THEN 0 ELSE 1 END) + (CASE WHEN \"CitationId\" IS NULL THEN 0 ELSE 1 END) + (CASE WHEN \"SourceId\" IS NULL THEN 0 ELSE 1 END) + (CASE WHEN \"RepositoryId\" IS NULL THEN 0 ELSE 1 END) + (CASE WHEN \"LinkedNoteId\" IS NULL THEN 0 ELSE 1 END) = 1");
                    table.ForeignKey(
                        name: "FK_ResearchNoteLinks_Citations_CitationId",
                        column: x => x.CitationId,
                        principalTable: "Citations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ResearchNoteLinks_Facts_FactId",
                        column: x => x.FactId,
                        principalTable: "Facts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ResearchNoteLinks_Persons_PersonId",
                        column: x => x.PersonId,
                        principalTable: "Persons",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ResearchNoteLinks_Relationships_RelationshipId",
                        column: x => x.RelationshipId,
                        principalTable: "Relationships",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ResearchNoteLinks_Repositories_RepositoryId",
                        column: x => x.RepositoryId,
                        principalTable: "Repositories",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ResearchNoteLinks_ResearchNotes_LinkedNoteId",
                        column: x => x.LinkedNoteId,
                        principalTable: "ResearchNotes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ResearchNoteLinks_ResearchNotes_NoteId",
                        column: x => x.NoteId,
                        principalTable: "ResearchNotes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ResearchNoteLinks_Sources_SourceId",
                        column: x => x.SourceId,
                        principalTable: "Sources",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ResearchNoteLinks_CitationId",
                table: "ResearchNoteLinks",
                column: "CitationId");

            migrationBuilder.CreateIndex(
                name: "IX_ResearchNoteLinks_FactId",
                table: "ResearchNoteLinks",
                column: "FactId");

            migrationBuilder.CreateIndex(
                name: "IX_ResearchNoteLinks_LinkedNoteId",
                table: "ResearchNoteLinks",
                column: "LinkedNoteId");

            migrationBuilder.CreateIndex(
                name: "IX_ResearchNoteLinks_NoteId",
                table: "ResearchNoteLinks",
                column: "NoteId");

            migrationBuilder.CreateIndex(
                name: "IX_ResearchNoteLinks_NoteId_CitationId",
                table: "ResearchNoteLinks",
                columns: new[] { "NoteId", "CitationId" },
                unique: true,
                filter: "\"DeletedAt\" IS NULL AND \"CitationId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_ResearchNoteLinks_NoteId_FactId",
                table: "ResearchNoteLinks",
                columns: new[] { "NoteId", "FactId" },
                unique: true,
                filter: "\"DeletedAt\" IS NULL AND \"FactId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_ResearchNoteLinks_NoteId_LinkedNoteId",
                table: "ResearchNoteLinks",
                columns: new[] { "NoteId", "LinkedNoteId" },
                unique: true,
                filter: "\"DeletedAt\" IS NULL AND \"LinkedNoteId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_ResearchNoteLinks_NoteId_Number",
                table: "ResearchNoteLinks",
                columns: new[] { "NoteId", "Number" },
                unique: true,
                filter: "\"Number\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_ResearchNoteLinks_NoteId_PersonId",
                table: "ResearchNoteLinks",
                columns: new[] { "NoteId", "PersonId" },
                unique: true,
                filter: "\"DeletedAt\" IS NULL AND \"PersonId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_ResearchNoteLinks_NoteId_RelationshipId",
                table: "ResearchNoteLinks",
                columns: new[] { "NoteId", "RelationshipId" },
                unique: true,
                filter: "\"DeletedAt\" IS NULL AND \"RelationshipId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_ResearchNoteLinks_NoteId_RepositoryId",
                table: "ResearchNoteLinks",
                columns: new[] { "NoteId", "RepositoryId" },
                unique: true,
                filter: "\"DeletedAt\" IS NULL AND \"RepositoryId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_ResearchNoteLinks_NoteId_SourceId",
                table: "ResearchNoteLinks",
                columns: new[] { "NoteId", "SourceId" },
                unique: true,
                filter: "\"DeletedAt\" IS NULL AND \"SourceId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_ResearchNoteLinks_PersonId",
                table: "ResearchNoteLinks",
                column: "PersonId");

            migrationBuilder.CreateIndex(
                name: "IX_ResearchNoteLinks_RelationshipId",
                table: "ResearchNoteLinks",
                column: "RelationshipId");

            migrationBuilder.CreateIndex(
                name: "IX_ResearchNoteLinks_RepositoryId",
                table: "ResearchNoteLinks",
                column: "RepositoryId");

            migrationBuilder.CreateIndex(
                name: "IX_ResearchNoteLinks_SourceId",
                table: "ResearchNoteLinks",
                column: "SourceId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ResearchNoteLinks");

            migrationBuilder.DropTable(
                name: "ResearchNotes");
        }
    }
}

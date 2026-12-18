using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kapwa.Core.Migrations
{
    /// <inheritdoc />
    public partial class AddAssociations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_CitationLinks_OneTarget",
                table: "CitationLinks");

            migrationBuilder.AddColumn<Guid>(
                name: "AssociationId",
                table: "CitationLinks",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "Associations",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    FromPersonId = table.Column<Guid>(type: "uuid", nullable: false),
                    ToPersonId = table.Column<Guid>(type: "uuid", nullable: false),
                    Role = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                    Notes = table.Column<string>(type: "text", nullable: true),
                    Order = table.Column<int>(type: "integer", nullable: false),
                    Version = table.Column<int>(type: "integer", nullable: false, defaultValue: 1),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    DeletedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Associations", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Associations_Persons_FromPersonId",
                        column: x => x.FromPersonId,
                        principalTable: "Persons",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Associations_Persons_ToPersonId",
                        column: x => x.ToPersonId,
                        principalTable: "Persons",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_CitationLinks_AssociationId",
                table: "CitationLinks",
                column: "AssociationId");

            migrationBuilder.CreateIndex(
                name: "IX_CitationLinks_CitationId_AssociationId",
                table: "CitationLinks",
                columns: new[] { "CitationId", "AssociationId" },
                unique: true,
                filter: "\"DeletedAt\" IS NULL AND \"AssociationId\" IS NOT NULL");

            migrationBuilder.AddCheckConstraint(
                name: "CK_CitationLinks_OneTarget",
                table: "CitationLinks",
                sql: "(CASE WHEN \"FactId\" IS NULL THEN 0 ELSE 1 END) + (CASE WHEN \"RelationshipId\" IS NULL THEN 0 ELSE 1 END) + (CASE WHEN \"AssociationId\" IS NULL THEN 0 ELSE 1 END) = 1");

            migrationBuilder.CreateIndex(
                name: "IX_Associations_FromPersonId",
                table: "Associations",
                column: "FromPersonId");

            migrationBuilder.CreateIndex(
                name: "IX_Associations_ToPersonId",
                table: "Associations",
                column: "ToPersonId");

            migrationBuilder.AddForeignKey(
                name: "FK_CitationLinks_Associations_AssociationId",
                table: "CitationLinks",
                column: "AssociationId",
                principalTable: "Associations",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_CitationLinks_Associations_AssociationId",
                table: "CitationLinks");

            migrationBuilder.DropTable(
                name: "Associations");

            migrationBuilder.DropIndex(
                name: "IX_CitationLinks_AssociationId",
                table: "CitationLinks");

            migrationBuilder.DropIndex(
                name: "IX_CitationLinks_CitationId_AssociationId",
                table: "CitationLinks");

            migrationBuilder.DropCheckConstraint(
                name: "CK_CitationLinks_OneTarget",
                table: "CitationLinks");

            migrationBuilder.DropColumn(
                name: "AssociationId",
                table: "CitationLinks");

            migrationBuilder.AddCheckConstraint(
                name: "CK_CitationLinks_OneTarget",
                table: "CitationLinks",
                sql: "(\"FactId\" IS NULL) <> (\"RelationshipId\" IS NULL)");
        }
    }
}

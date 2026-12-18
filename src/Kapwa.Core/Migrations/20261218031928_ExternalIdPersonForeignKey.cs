using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kapwa.Core.Migrations
{
    /// <inheritdoc />
    public partial class ExternalIdPersonForeignKey : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Only persons carry external IDs. The ones MoveCitationsOntoCopies took off citations are already deleted
            // and have no person to point at, so they go; the audit log keeps their history.
            migrationBuilder.Sql("""DELETE FROM "ExternalIds" WHERE "RecordType" <> 'person';""");

            migrationBuilder.DropColumn(
                name: "RecordType",
                table: "ExternalIds");

            migrationBuilder.RenameColumn(
                name: "RecordId",
                table: "ExternalIds",
                newName: "PersonId");

            migrationBuilder.CreateIndex(
                name: "IX_ExternalIds_PersonId",
                table: "ExternalIds",
                column: "PersonId");

            migrationBuilder.AddForeignKey(
                name: "FK_ExternalIds_Persons_PersonId",
                table: "ExternalIds",
                column: "PersonId",
                principalTable: "Persons",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_ExternalIds_Persons_PersonId",
                table: "ExternalIds");

            migrationBuilder.DropIndex(
                name: "IX_ExternalIds_PersonId",
                table: "ExternalIds");

            migrationBuilder.RenameColumn(
                name: "PersonId",
                table: "ExternalIds",
                newName: "RecordId");

            migrationBuilder.AddColumn<string>(
                name: "RecordType",
                table: "ExternalIds",
                type: "character varying(512)",
                maxLength: 512,
                nullable: false,
                defaultValue: "person");
        }
    }
}

using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kapwa.Core.Migrations
{
    /// <inheritdoc />
    public partial class AddHoldingFiles : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<Guid>(
                name: "CitationHoldingId",
                table: "Media",
                type: "uuid",
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "uuid");

            migrationBuilder.AddColumn<string>(
                name: "FileName",
                table: "Media",
                type: "character varying(512)",
                maxLength: 512,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "HoldingId",
                table: "Media",
                type: "uuid",
                nullable: true);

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
                sql: "(\"CitationHoldingId\" IS NULL) <> (\"HoldingId\" IS NULL)");

            migrationBuilder.AddForeignKey(
                name: "FK_Media_Holdings_HoldingId",
                table: "Media",
                column: "HoldingId",
                principalTable: "Holdings",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Media_Holdings_HoldingId",
                table: "Media");

            migrationBuilder.DropIndex(
                name: "IX_Media_HoldingId",
                table: "Media");

            migrationBuilder.DropIndex(
                name: "IX_Media_HoldingId_Sha256",
                table: "Media");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Media_OneOwner",
                table: "Media");

            migrationBuilder.DropColumn(
                name: "FileName",
                table: "Media");

            migrationBuilder.DropColumn(
                name: "HoldingId",
                table: "Media");

            migrationBuilder.AlterColumn<Guid>(
                name: "CitationHoldingId",
                table: "Media",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
                oldClrType: typeof(Guid),
                oldType: "uuid",
                oldNullable: true);
        }
    }
}

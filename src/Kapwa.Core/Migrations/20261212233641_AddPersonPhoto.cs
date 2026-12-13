using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kapwa.Core.Migrations
{
    /// <inheritdoc />
    public partial class AddPersonPhoto : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<double>(
                name: "PhotoFrameHeight",
                table: "Persons",
                type: "double precision",
                nullable: true);

            migrationBuilder.AddColumn<double>(
                name: "PhotoFrameLeft",
                table: "Persons",
                type: "double precision",
                nullable: true);

            migrationBuilder.AddColumn<double>(
                name: "PhotoFrameTop",
                table: "Persons",
                type: "double precision",
                nullable: true);

            migrationBuilder.AddColumn<double>(
                name: "PhotoFrameWidth",
                table: "Persons",
                type: "double precision",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "PhotoFromCitationImageId",
                table: "Persons",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "PhotoFromMediaId",
                table: "Persons",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PhotoKey",
                table: "Persons",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Persons_PhotoFromCitationImageId",
                table: "Persons",
                column: "PhotoFromCitationImageId");

            migrationBuilder.CreateIndex(
                name: "IX_Persons_PhotoFromMediaId",
                table: "Persons",
                column: "PhotoFromMediaId");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Persons_PhotoFromOne",
                table: "Persons",
                sql: "\"PhotoFromMediaId\" IS NULL OR \"PhotoFromCitationImageId\" IS NULL");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Persons_PhotoWhole",
                table: "Persons",
                sql: "(\"PhotoKey\" IS NULL AND \"PhotoFrameLeft\" IS NULL AND \"PhotoFrameTop\" IS NULL AND \"PhotoFrameWidth\" IS NULL AND \"PhotoFrameHeight\" IS NULL) OR (\"PhotoKey\" IS NOT NULL AND \"PhotoFrameLeft\" IS NOT NULL AND \"PhotoFrameTop\" IS NOT NULL AND \"PhotoFrameWidth\" IS NOT NULL AND \"PhotoFrameHeight\" IS NOT NULL)");

            migrationBuilder.AddForeignKey(
                name: "FK_Persons_CitationImages_PhotoFromCitationImageId",
                table: "Persons",
                column: "PhotoFromCitationImageId",
                principalTable: "CitationImages",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_Persons_Media_PhotoFromMediaId",
                table: "Persons",
                column: "PhotoFromMediaId",
                principalTable: "Media",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Persons_CitationImages_PhotoFromCitationImageId",
                table: "Persons");

            migrationBuilder.DropForeignKey(
                name: "FK_Persons_Media_PhotoFromMediaId",
                table: "Persons");

            migrationBuilder.DropIndex(
                name: "IX_Persons_PhotoFromCitationImageId",
                table: "Persons");

            migrationBuilder.DropIndex(
                name: "IX_Persons_PhotoFromMediaId",
                table: "Persons");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Persons_PhotoFromOne",
                table: "Persons");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Persons_PhotoWhole",
                table: "Persons");

            migrationBuilder.DropColumn(
                name: "PhotoFrameHeight",
                table: "Persons");

            migrationBuilder.DropColumn(
                name: "PhotoFrameLeft",
                table: "Persons");

            migrationBuilder.DropColumn(
                name: "PhotoFrameTop",
                table: "Persons");

            migrationBuilder.DropColumn(
                name: "PhotoFrameWidth",
                table: "Persons");

            migrationBuilder.DropColumn(
                name: "PhotoFromCitationImageId",
                table: "Persons");

            migrationBuilder.DropColumn(
                name: "PhotoFromMediaId",
                table: "Persons");

            migrationBuilder.DropColumn(
                name: "PhotoKey",
                table: "Persons");
        }
    }
}

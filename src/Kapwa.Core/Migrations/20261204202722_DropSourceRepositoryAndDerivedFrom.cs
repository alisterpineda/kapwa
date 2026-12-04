using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kapwa.Core.Migrations
{
    /// <inheritdoc />
    public partial class DropSourceRepositoryAndDerivedFrom : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Sources_Repositories_RepositoryId",
                table: "Sources");

            migrationBuilder.DropForeignKey(
                name: "FK_Sources_Sources_DerivedFromSourceId",
                table: "Sources");

            migrationBuilder.DropIndex(
                name: "IX_Sources_DerivedFromSourceId",
                table: "Sources");

            migrationBuilder.DropIndex(
                name: "IX_Sources_RepositoryId",
                table: "Sources");

            migrationBuilder.DropColumn(
                name: "DerivedFromSourceId",
                table: "Sources");

            migrationBuilder.DropColumn(
                name: "RepositoryId",
                table: "Sources");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "DerivedFromSourceId",
                table: "Sources",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "RepositoryId",
                table: "Sources",
                type: "uuid",
                nullable: true);

            migrationBuilder.Sql(
                """
                UPDATE "Sources" s SET "RepositoryId" = (
                    SELECT h."RepositoryId" FROM "Holdings" h
                    WHERE h."SourceId" = s."Id" AND h."DeletedAt" IS NULL
                    ORDER BY h."CreatedAt", h."Id" LIMIT 1);
                """);

            migrationBuilder.CreateIndex(
                name: "IX_Sources_DerivedFromSourceId",
                table: "Sources",
                column: "DerivedFromSourceId");

            migrationBuilder.CreateIndex(
                name: "IX_Sources_RepositoryId",
                table: "Sources",
                column: "RepositoryId");

            migrationBuilder.AddForeignKey(
                name: "FK_Sources_Repositories_RepositoryId",
                table: "Sources",
                column: "RepositoryId",
                principalTable: "Repositories",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_Sources_Sources_DerivedFromSourceId",
                table: "Sources",
                column: "DerivedFromSourceId",
                principalTable: "Sources",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }
    }
}

using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kapwa.Core.Migrations
{
    /// <inheritdoc />
    public partial class KeyIssuesById : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // The issues are derived from the tree, and the check at startup finds them again. Kept, the rows would share one empty ID.
            migrationBuilder.Sql("""DELETE FROM "Issues";""");

            migrationBuilder.DropForeignKey(
                name: "FK_IssueRecords_Issues_IssueKey",
                table: "IssueRecords");

            migrationBuilder.DropPrimaryKey(
                name: "PK_Issues",
                table: "Issues");

            migrationBuilder.DropIndex(
                name: "IX_IssueRecords_IssueKey",
                table: "IssueRecords");

            migrationBuilder.DropColumn(
                name: "IssueKey",
                table: "IssueRecords");

            migrationBuilder.AddColumn<Guid>(
                name: "Id",
                table: "Issues",
                type: "uuid",
                nullable: false);

            migrationBuilder.AddColumn<Guid>(
                name: "IssueId",
                table: "IssueRecords",
                type: "uuid",
                nullable: false);

            migrationBuilder.AddPrimaryKey(
                name: "PK_Issues",
                table: "Issues",
                column: "Id");

            migrationBuilder.CreateIndex(
                name: "IX_Issues_Key",
                table: "Issues",
                column: "Key",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_IssueRecords_IssueId",
                table: "IssueRecords",
                column: "IssueId");

            migrationBuilder.AddForeignKey(
                name: "FK_IssueRecords_Issues_IssueId",
                table: "IssueRecords",
                column: "IssueId",
                principalTable: "Issues",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // As in Up: the next check stores the issues again, and kept rows would name no issue's key.
            migrationBuilder.Sql("""DELETE FROM "Issues";""");

            migrationBuilder.DropForeignKey(
                name: "FK_IssueRecords_Issues_IssueId",
                table: "IssueRecords");

            migrationBuilder.DropPrimaryKey(
                name: "PK_Issues",
                table: "Issues");

            migrationBuilder.DropIndex(
                name: "IX_Issues_Key",
                table: "Issues");

            migrationBuilder.DropIndex(
                name: "IX_IssueRecords_IssueId",
                table: "IssueRecords");

            migrationBuilder.DropColumn(
                name: "Id",
                table: "Issues");

            migrationBuilder.DropColumn(
                name: "IssueId",
                table: "IssueRecords");

            migrationBuilder.AddColumn<string>(
                name: "IssueKey",
                table: "IssueRecords",
                type: "character varying(512)",
                nullable: false);

            migrationBuilder.AddPrimaryKey(
                name: "PK_Issues",
                table: "Issues",
                column: "Key");

            migrationBuilder.CreateIndex(
                name: "IX_IssueRecords_IssueKey",
                table: "IssueRecords",
                column: "IssueKey");

            migrationBuilder.AddForeignKey(
                name: "FK_IssueRecords_Issues_IssueKey",
                table: "IssueRecords",
                column: "IssueKey",
                principalTable: "Issues",
                principalColumn: "Key",
                onDelete: ReferentialAction.Cascade);
        }
    }
}

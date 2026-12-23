using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kapwa.Core.Migrations
{
    /// <inheritdoc />
    public partial class AddMergedPerson : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "MergedIntoPersonId",
                table: "Persons",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Persons_MergedIntoPersonId",
                table: "Persons",
                column: "MergedIntoPersonId");

            migrationBuilder.AddForeignKey(
                name: "FK_Persons_Persons_MergedIntoPersonId",
                table: "Persons",
                column: "MergedIntoPersonId",
                principalTable: "Persons",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Persons_Persons_MergedIntoPersonId",
                table: "Persons");

            migrationBuilder.DropIndex(
                name: "IX_Persons_MergedIntoPersonId",
                table: "Persons");

            migrationBuilder.DropColumn(
                name: "MergedIntoPersonId",
                table: "Persons");
        }
    }
}

using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kapwa.Core.Migrations
{
    /// <inheritdoc />
    public partial class AddPersonPortrait : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "PortraitMediaId",
                table: "Persons",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Persons_PortraitMediaId",
                table: "Persons",
                column: "PortraitMediaId");

            migrationBuilder.AddForeignKey(
                name: "FK_Persons_Media_PortraitMediaId",
                table: "Persons",
                column: "PortraitMediaId",
                principalTable: "Media",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Persons_Media_PortraitMediaId",
                table: "Persons");

            migrationBuilder.DropIndex(
                name: "IX_Persons_PortraitMediaId",
                table: "Persons");

            migrationBuilder.DropColumn(
                name: "PortraitMediaId",
                table: "Persons");
        }
    }
}

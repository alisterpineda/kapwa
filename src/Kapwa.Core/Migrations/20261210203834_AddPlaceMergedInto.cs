using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kapwa.Core.Migrations
{
    /// <inheritdoc />
    public partial class AddPlaceMergedInto : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "MergedIntoPlaceId",
                table: "Places",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Places_MergedIntoPlaceId",
                table: "Places",
                column: "MergedIntoPlaceId");

            migrationBuilder.AddForeignKey(
                name: "FK_Places_Places_MergedIntoPlaceId",
                table: "Places",
                column: "MergedIntoPlaceId",
                principalTable: "Places",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Places_Places_MergedIntoPlaceId",
                table: "Places");

            migrationBuilder.DropIndex(
                name: "IX_Places_MergedIntoPlaceId",
                table: "Places");

            migrationBuilder.DropColumn(
                name: "MergedIntoPlaceId",
                table: "Places");
        }
    }
}

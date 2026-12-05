using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kapwa.Core.Migrations
{
    /// <inheritdoc />
    public partial class AddRecordDates : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Calendar",
                table: "Sources",
                type: "character varying(512)",
                maxLength: 512,
                nullable: false,
                defaultValue: "gregorian");

            migrationBuilder.AddColumn<string>(
                name: "Date",
                table: "Sources",
                type: "character varying(512)",
                maxLength: 512,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DateAsWritten",
                table: "Sources",
                type: "character varying(512)",
                maxLength: 512,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DateQualifier",
                table: "Sources",
                type: "character varying(512)",
                maxLength: 512,
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "SortDate",
                table: "Sources",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "SortDateEnd",
                table: "Sources",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Calendar",
                table: "Citations",
                type: "character varying(512)",
                maxLength: 512,
                nullable: false,
                defaultValue: "gregorian");

            migrationBuilder.AddColumn<string>(
                name: "Date",
                table: "Citations",
                type: "character varying(512)",
                maxLength: 512,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DateAsWritten",
                table: "Citations",
                type: "character varying(512)",
                maxLength: 512,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DateQualifier",
                table: "Citations",
                type: "character varying(512)",
                maxLength: 512,
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "SortDate",
                table: "Citations",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "SortDateEnd",
                table: "Citations",
                type: "date",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Calendar",
                table: "Sources");

            migrationBuilder.DropColumn(
                name: "Date",
                table: "Sources");

            migrationBuilder.DropColumn(
                name: "DateAsWritten",
                table: "Sources");

            migrationBuilder.DropColumn(
                name: "DateQualifier",
                table: "Sources");

            migrationBuilder.DropColumn(
                name: "SortDate",
                table: "Sources");

            migrationBuilder.DropColumn(
                name: "SortDateEnd",
                table: "Sources");

            migrationBuilder.DropColumn(
                name: "Calendar",
                table: "Citations");

            migrationBuilder.DropColumn(
                name: "Date",
                table: "Citations");

            migrationBuilder.DropColumn(
                name: "DateAsWritten",
                table: "Citations");

            migrationBuilder.DropColumn(
                name: "DateQualifier",
                table: "Citations");

            migrationBuilder.DropColumn(
                name: "SortDate",
                table: "Citations");

            migrationBuilder.DropColumn(
                name: "SortDateEnd",
                table: "Citations");
        }
    }
}

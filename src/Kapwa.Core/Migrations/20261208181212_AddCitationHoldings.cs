using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kapwa.Core.Migrations
{
    /// <inheritdoc />
    public partial class AddCitationHoldings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "CitationHoldingId",
                table: "Media",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Locator",
                table: "Citations",
                type: "character varying(512)",
                maxLength: 512,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "CitationHoldings",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    CitationId = table.Column<Guid>(type: "uuid", nullable: false),
                    HoldingId = table.Column<Guid>(type: "uuid", nullable: false),
                    Locator = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: true),
                    Url = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: true),
                    Version = table.Column<int>(type: "integer", nullable: false, defaultValue: 1),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    DeletedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CitationHoldings", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CitationHoldings_Citations_CitationId",
                        column: x => x.CitationId,
                        principalTable: "Citations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CitationHoldings_Holdings_HoldingId",
                        column: x => x.HoldingId,
                        principalTable: "Holdings",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Media_CitationHoldingId",
                table: "Media",
                column: "CitationHoldingId");

            migrationBuilder.CreateIndex(
                name: "IX_CitationHoldings_CitationId_HoldingId",
                table: "CitationHoldings",
                columns: new[] { "CitationId", "HoldingId" },
                unique: true,
                filter: "\"DeletedAt\" IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_CitationHoldings_HoldingId",
                table: "CitationHoldings",
                column: "HoldingId");

            migrationBuilder.AddForeignKey(
                name: "FK_Media_CitationHoldings_CitationHoldingId",
                table: "Media",
                column: "CitationHoldingId",
                principalTable: "CitationHoldings",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Media_CitationHoldings_CitationHoldingId",
                table: "Media");

            migrationBuilder.DropTable(
                name: "CitationHoldings");

            migrationBuilder.DropIndex(
                name: "IX_Media_CitationHoldingId",
                table: "Media");

            migrationBuilder.DropColumn(
                name: "CitationHoldingId",
                table: "Media");

            migrationBuilder.DropColumn(
                name: "Locator",
                table: "Citations");
        }
    }
}

using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kapwa.Core.Migrations
{
    /// <inheritdoc />
    public partial class AddPersonLives : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "PersonLives",
                columns: table => new
                {
                    PersonId = table.Column<Guid>(type: "uuid", nullable: false),
                    DeathReason = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: true),
                    DiedBy = table.Column<DateOnly>(type: "date", nullable: true),
                    BornBy = table.Column<DateOnly>(type: "date", nullable: true),
                    BornByReason = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: true),
                    BornByYear = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PersonLives", x => x.PersonId);
                    table.ForeignKey(
                        name: "FK_PersonLives_Persons_PersonId",
                        column: x => x.PersonId,
                        principalTable: "Persons",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "PersonLives");
        }
    }
}

using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kapwa.Core.Migrations
{
    /// <inheritdoc />
    public partial class ModelCompletion : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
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

            migrationBuilder.AddColumn<string>(
                name: "SearchText",
                table: "Sources",
                type: "text",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<int>(
                name: "TemplateVersion",
                table: "Sources",
                type: "integer",
                nullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "Status",
                table: "Relationships",
                type: "character varying(512)",
                maxLength: 512,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(512)",
                oldMaxLength: 512);

            migrationBuilder.AddColumn<int>(
                name: "Order",
                table: "Relationships",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "SearchText",
                table: "PersonNames",
                type: "text",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "SortKey",
                table: "PersonNames",
                type: "text",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "Calendar",
                table: "Facts",
                type: "character varying(512)",
                maxLength: 512,
                nullable: false,
                defaultValue: "gregorian");

            migrationBuilder.AddColumn<string>(
                name: "Date",
                table: "Facts",
                type: "character varying(512)",
                maxLength: 512,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DateQualifier",
                table: "Facts",
                type: "character varying(512)",
                maxLength: 512,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Order",
                table: "Facts",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<Guid>(
                name: "PlaceId",
                table: "Facts",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "SortDate",
                table: "Facts",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "SortDateEnd",
                table: "Facts",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Calendar",
                table: "Claims",
                type: "character varying(512)",
                maxLength: 512,
                nullable: false,
                defaultValue: "gregorian");

            migrationBuilder.AddColumn<string>(
                name: "Date",
                table: "Claims",
                type: "character varying(512)",
                maxLength: 512,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DateQualifier",
                table: "Claims",
                type: "character varying(512)",
                maxLength: 512,
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "SortDate",
                table: "Claims",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "SortDateEnd",
                table: "Claims",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Position",
                table: "ClaimParticipants",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "TemplateVersion",
                table: "Citations",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "ExternalIds",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    RecordType = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                    RecordId = table.Column<Guid>(type: "uuid", nullable: false),
                    System = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                    Value = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                    TreeId = table.Column<Guid>(type: "uuid", nullable: false),
                    Version = table.Column<int>(type: "integer", nullable: false, defaultValue: 1),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    DeletedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ExternalIds", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ExternalIds_Trees_TreeId",
                        column: x => x.TreeId,
                        principalTable: "Trees",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "Media",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    CitationId = table.Column<Guid>(type: "uuid", nullable: false),
                    ContentType = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                    ByteSize = table.Column<long>(type: "bigint", nullable: false),
                    Sha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Caption = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true),
                    TreeId = table.Column<Guid>(type: "uuid", nullable: false),
                    Version = table.Column<int>(type: "integer", nullable: false, defaultValue: 1),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    DeletedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Media", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Media_Citations_CitationId",
                        column: x => x.CitationId,
                        principalTable: "Citations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Media_Trees_TreeId",
                        column: x => x.TreeId,
                        principalTable: "Trees",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "NameParts",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    PersonNameId = table.Column<Guid>(type: "uuid", nullable: false),
                    Position = table.Column<int>(type: "integer", nullable: false),
                    Type = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                    Value = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                    TreeId = table.Column<Guid>(type: "uuid", nullable: false),
                    Version = table.Column<int>(type: "integer", nullable: false, defaultValue: 1),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    DeletedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_NameParts", x => x.Id);
                    table.ForeignKey(
                        name: "FK_NameParts_PersonNames_PersonNameId",
                        column: x => x.PersonNameId,
                        principalTable: "PersonNames",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_NameParts_Trees_TreeId",
                        column: x => x.TreeId,
                        principalTable: "Trees",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "Places",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                    ParentPlaceId = table.Column<Guid>(type: "uuid", nullable: true),
                    SearchText = table.Column<string>(type: "text", nullable: false),
                    TreeId = table.Column<Guid>(type: "uuid", nullable: false),
                    Version = table.Column<int>(type: "integer", nullable: false, defaultValue: 1),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    DeletedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Places", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Places_Places_ParentPlaceId",
                        column: x => x.ParentPlaceId,
                        principalTable: "Places",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Places_Trees_TreeId",
                        column: x => x.TreeId,
                        principalTable: "Trees",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "Repositories",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                    SearchText = table.Column<string>(type: "text", nullable: false),
                    TreeId = table.Column<Guid>(type: "uuid", nullable: false),
                    Version = table.Column<int>(type: "integer", nullable: false, defaultValue: 1),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    DeletedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Repositories", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Repositories_Trees_TreeId",
                        column: x => x.TreeId,
                        principalTable: "Trees",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Sources_DerivedFromSourceId",
                table: "Sources",
                column: "DerivedFromSourceId");

            migrationBuilder.CreateIndex(
                name: "IX_Sources_RepositoryId",
                table: "Sources",
                column: "RepositoryId");

            migrationBuilder.CreateIndex(
                name: "IX_Facts_PlaceId",
                table: "Facts",
                column: "PlaceId");

            migrationBuilder.CreateIndex(
                name: "IX_ExternalIds_TreeId_System_Value",
                table: "ExternalIds",
                columns: new[] { "TreeId", "System", "Value" },
                unique: true,
                filter: "\"DeletedAt\" IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Media_CitationId_Sha256",
                table: "Media",
                columns: new[] { "CitationId", "Sha256" },
                unique: true,
                filter: "\"DeletedAt\" IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Media_TreeId",
                table: "Media",
                column: "TreeId");

            migrationBuilder.CreateIndex(
                name: "IX_NameParts_PersonNameId",
                table: "NameParts",
                column: "PersonNameId");

            migrationBuilder.CreateIndex(
                name: "IX_NameParts_TreeId",
                table: "NameParts",
                column: "TreeId");

            migrationBuilder.CreateIndex(
                name: "IX_Places_ParentPlaceId",
                table: "Places",
                column: "ParentPlaceId");

            migrationBuilder.CreateIndex(
                name: "IX_Places_TreeId",
                table: "Places",
                column: "TreeId");

            migrationBuilder.CreateIndex(
                name: "IX_Repositories_TreeId",
                table: "Repositories",
                column: "TreeId");

            migrationBuilder.AddForeignKey(
                name: "FK_Facts_Places_PlaceId",
                table: "Facts",
                column: "PlaceId",
                principalTable: "Places",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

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

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Facts_Places_PlaceId",
                table: "Facts");

            migrationBuilder.DropForeignKey(
                name: "FK_Sources_Repositories_RepositoryId",
                table: "Sources");

            migrationBuilder.DropForeignKey(
                name: "FK_Sources_Sources_DerivedFromSourceId",
                table: "Sources");

            migrationBuilder.DropTable(
                name: "ExternalIds");

            migrationBuilder.DropTable(
                name: "Media");

            migrationBuilder.DropTable(
                name: "NameParts");

            migrationBuilder.DropTable(
                name: "Places");

            migrationBuilder.DropTable(
                name: "Repositories");

            migrationBuilder.DropIndex(
                name: "IX_Sources_DerivedFromSourceId",
                table: "Sources");

            migrationBuilder.DropIndex(
                name: "IX_Sources_RepositoryId",
                table: "Sources");

            migrationBuilder.DropIndex(
                name: "IX_Facts_PlaceId",
                table: "Facts");

            migrationBuilder.DropColumn(
                name: "DerivedFromSourceId",
                table: "Sources");

            migrationBuilder.DropColumn(
                name: "RepositoryId",
                table: "Sources");

            migrationBuilder.DropColumn(
                name: "SearchText",
                table: "Sources");

            migrationBuilder.DropColumn(
                name: "TemplateVersion",
                table: "Sources");

            migrationBuilder.DropColumn(
                name: "Order",
                table: "Relationships");

            migrationBuilder.DropColumn(
                name: "SearchText",
                table: "PersonNames");

            migrationBuilder.DropColumn(
                name: "SortKey",
                table: "PersonNames");

            migrationBuilder.DropColumn(
                name: "Calendar",
                table: "Facts");

            migrationBuilder.DropColumn(
                name: "Date",
                table: "Facts");

            migrationBuilder.DropColumn(
                name: "DateQualifier",
                table: "Facts");

            migrationBuilder.DropColumn(
                name: "Order",
                table: "Facts");

            migrationBuilder.DropColumn(
                name: "PlaceId",
                table: "Facts");

            migrationBuilder.DropColumn(
                name: "SortDate",
                table: "Facts");

            migrationBuilder.DropColumn(
                name: "SortDateEnd",
                table: "Facts");

            migrationBuilder.DropColumn(
                name: "Calendar",
                table: "Claims");

            migrationBuilder.DropColumn(
                name: "Date",
                table: "Claims");

            migrationBuilder.DropColumn(
                name: "DateQualifier",
                table: "Claims");

            migrationBuilder.DropColumn(
                name: "SortDate",
                table: "Claims");

            migrationBuilder.DropColumn(
                name: "SortDateEnd",
                table: "Claims");

            migrationBuilder.DropColumn(
                name: "Position",
                table: "ClaimParticipants");

            migrationBuilder.DropColumn(
                name: "TemplateVersion",
                table: "Citations");

            migrationBuilder.AlterColumn<string>(
                name: "Status",
                table: "Relationships",
                type: "character varying(512)",
                maxLength: 512,
                nullable: false,
                defaultValue: "",
                oldClrType: typeof(string),
                oldType: "character varying(512)",
                oldMaxLength: 512,
                oldNullable: true);
        }
    }
}

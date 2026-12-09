using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kapwa.Core.Migrations
{
    /// <inheritdoc />
    public partial class TextClientId : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                ALTER TABLE "AuditEntries" ALTER COLUMN "ClientId" TYPE character varying(256) USING "ClientName";
                """);

            migrationBuilder.DropColumn(
                name: "ClientName",
                table: "AuditEntries");

            migrationBuilder.DropIndex(
                name: "IX_IdempotencyRecords_UserId_ClientId_Key",
                table: "IdempotencyRecords");

            migrationBuilder.Sql(
                """
                ALTER TABLE "IdempotencyRecords" ALTER COLUMN "ClientId" TYPE character varying(256) USING "ClientId"::text;
                """);

            migrationBuilder.CreateIndex(
                name: "IX_IdempotencyRecords_UserId_ClientId_Key",
                table: "IdempotencyRecords",
                columns: ["UserId", "ClientId", "Key"],
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_IdempotencyRecords_UserId_ClientId_Key",
                table: "IdempotencyRecords");

            migrationBuilder.Sql(
                """
                ALTER TABLE "IdempotencyRecords" ALTER COLUMN "ClientId" TYPE uuid USING
                    CASE
                        WHEN "ClientId" ~ '^[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}$' THEN "ClientId"::uuid
                        ELSE md5("ClientId")::uuid
                    END;
                """);

            migrationBuilder.CreateIndex(
                name: "IX_IdempotencyRecords_UserId_ClientId_Key",
                table: "IdempotencyRecords",
                columns: ["UserId", "ClientId", "Key"],
                unique: true);

            migrationBuilder.AddColumn<string>(
                name: "ClientName",
                table: "AuditEntries",
                type: "character varying(256)",
                maxLength: 256,
                nullable: false,
                defaultValue: "");

            migrationBuilder.Sql(
                """
                UPDATE "AuditEntries" SET "ClientName" = "ClientId";

                ALTER TABLE "AuditEntries" ALTER COLUMN "ClientId" TYPE uuid USING
                    CASE
                        WHEN "ClientId" ~ '^[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}$' THEN "ClientId"::uuid
                        ELSE '00000000-0000-0000-0000-000000000000'::uuid
                    END;
                """);
        }
    }
}

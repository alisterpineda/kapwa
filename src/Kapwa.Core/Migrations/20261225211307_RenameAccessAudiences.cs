using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kapwa.Core.Migrations
{
    /// <inheritdoc />
    public partial class RenameAccessAudiences : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder) =>
            // What was saved for visitors is the public's and what was saved for viewers is the guests'. Guests also keep what
            // viewers read by default: in a row saved without a setting, and as a row of their own where an install that has
            // users never saved one.
            migrationBuilder.Sql(
                """
                UPDATE "InstanceSettings"
                SET "Value" = ("Value" - 'visitors' - 'viewers') || jsonb_build_object(
                    'public', COALESCE("Value" -> 'visitors', '{}'::jsonb),
                    'guests', '{"level":"visible","sourceFiles":true,"memos":true}'::jsonb || COALESCE("Value" -> 'viewers', '{}'::jsonb))
                WHERE "Key" = 'access';

                INSERT INTO "InstanceSettings" ("Id", "Key", "Value", "Version", "CreatedAt")
                SELECT gen_random_uuid(), 'access', '{"guests":{"level":"visible","sourceFiles":true,"memos":true}}'::jsonb, 1, now()
                WHERE EXISTS (SELECT 1 FROM "Users") AND NOT EXISTS (SELECT 1 FROM "InstanceSettings" WHERE "Key" = 'access');
                """);

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder) =>
            // A row may hold only one of the two, and the other stays left out rather than being stored as null.
            migrationBuilder.Sql(
                """
                UPDATE "InstanceSettings"
                SET "Value" = ("Value" - 'public' - 'guests') || jsonb_strip_nulls(jsonb_build_object(
                    'visitors', "Value" -> 'public',
                    'viewers', "Value" -> 'guests'))
                WHERE "Key" = 'access';
                """);
    }
}

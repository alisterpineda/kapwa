using System.Text.Json;

using Kapwa.Core;
using Kapwa.Tests.Integration.Support;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations;

using Xunit;

using static Kapwa.Tests.Integration.Support.LivingSettings;

namespace Kapwa.Tests.Integration.Core;

// What an upgrade does to the access settings saved while the audiences were called visitors and viewers. The stored JSON
// is read as it is, so that the defaults in code cannot hide a row or a field the migration left out.
public class AccessAudienceMigrationTests(PostgresFixture postgres)
{
    private const string BeforeRename = "AddUserPreferences";

    [Fact]
    public async Task Saved_settings_for_visitors_and_viewers_become_the_publics_and_the_guests()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        TestDatabase database = await DatabaseBeforeRenameAsync(ct);

        // Every value is the opposite of its default, or of unset.
        await StoreAsync(
            database,
            """
            {"publicAccess":true,
             "visitors":{"level":"visible","sourceFiles":true,"memos":true},
             "viewers":{"level":"masked","sourceFiles":false,"memos":false},
             "recentDeathYears":25,
             "infersDeaths":true}
            """,
            ct);

        await MigrateAsync(database, null, ct);

        JsonElement stored = await StoredAsync(database, ct);
        Assert.Equal(
            ["guests", "infersDeaths", "public", "publicAccess", "recentDeathYears"],
            stored.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));
        AssertAudience(stored.GetProperty("public"), "visible", sourceFiles: true, memos: true);
        AssertAudience(stored.GetProperty("guests"), "masked", sourceFiles: false, memos: false);
        Assert.True(stored.GetProperty("publicAccess").GetBoolean());
        Assert.Equal(25, stored.GetProperty("recentDeathYears").GetInt32());
        Assert.True(stored.GetProperty("infersDeaths").GetBoolean());
    }

    [Theory]
    [InlineData("""{"publicAccess":false,"viewers":{"level":"visible","sourceFiles":true}}""")]
    [InlineData("""{"publicAccess":true}""")]
    public async Task Guests_keep_memos_where_the_settings_were_saved_before_memos_had_one(string saved)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        TestDatabase database = await DatabaseBeforeRenameAsync(ct);
        await StoreAsync(database, saved, ct);

        await MigrateAsync(database, null, ct);

        Assert.True((await StoredAsync(database, ct)).GetProperty("guests").GetProperty("memos").GetBoolean());
    }

    [Fact]
    public async Task An_install_with_users_and_no_saved_settings_saves_what_viewers_saw()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        TestDatabase used = await DatabaseBeforeRenameAsync(ct);
        TestDatabase unused = await DatabaseBeforeRenameAsync(ct);
        await InsertUserAsync(used, "ana", "Admin", ct);

        await MigrateAsync(used, null, ct);
        await MigrateAsync(unused, null, ct);

        AssertAudience((await StoredAsync(used, ct)).GetProperty("guests"), "visible", sourceFiles: true, memos: true);
        Assert.Equal(0, await new TestDb(unused.ConnectionString).CountAsync("""SELECT count(*) FROM "InstanceSettings" WHERE "Key" = 'access'""", ct));
    }

    [Fact]
    public async Task Every_viewer_becomes_a_guest_and_nobody_else_changes()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        TestDatabase database = await DatabaseBeforeRenameAsync(ct);
        foreach (string role in new[] { "Admin", "Editor", "Viewer", "None" })
        {
            await InsertUserAsync(database, role.ToLowerInvariant(), role, ct);
        }

        await MigrateAsync(database, null, ct);

        Assert.Equal(
            ["admin Admin", "editor Editor", "none None", "viewer Guest"],
            await new TestDb(database.ConnectionString).QueryStringsAsync(
                """SELECT "UserName" || ' ' || "Role" FROM "Users" ORDER BY "UserName" """, ct));
    }

    private static Task InsertUserAsync(TestDatabase database, string name, string role, CancellationToken ct) =>
        new TestDb(database.ConnectionString).ExecuteAsync(
            """
            INSERT INTO "Users" ("Id", "UserName", "NormalizedUserName", "Role", "AccessFailedCount", "EmailConfirmed", "LockoutEnabled", "PhoneNumberConfirmed", "TwoFactorEnabled", "CreatedAt")
            VALUES (gen_random_uuid(), @name, upper(@name), @role, 0, false, false, false, false, now())
            """,
            ct,
            ("name", name),
            ("role", role));

    private async Task<TestDatabase> DatabaseBeforeRenameAsync(CancellationToken ct)
    {
        TestDatabase database = new(await postgres.CreateEmptyDatabaseAsync());
        await MigrateAsync(database, BeforeRename, ct);
        return database;
    }

    // Null migrates to the latest.
    private static async Task MigrateAsync(TestDatabase database, string? target, CancellationToken ct)
    {
        await using KapwaDbContext db = database.CreateDbContext();
        await db.Database.MigrateAsync(target, ct);
    }

    private static Task StoreAsync(TestDatabase database, string value, CancellationToken ct) =>
        new TestDb(database.ConnectionString).ExecuteAsync(
            """
            INSERT INTO "InstanceSettings" ("Id", "Key", "Value", "Version", "CreatedAt")
            VALUES (gen_random_uuid(), 'access', CAST(@value AS jsonb), 1, now())
            """,
            ct,
            ("value", value));

    private static async Task<JsonElement> StoredAsync(TestDatabase database, CancellationToken ct) =>
        JsonElement.Parse(Assert.Single(await new TestDb(database.ConnectionString).QueryStringsAsync(
            """SELECT "Value"::text FROM "InstanceSettings" WHERE "Key" = 'access'""", ct)));
}

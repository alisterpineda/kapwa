using System.Net;
using System.Text.Json;

using Kapwa.Api;
using Kapwa.Core;
using Kapwa.Core.Model;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

using Xunit;

namespace Kapwa.Tests.Integration.Host;

public class BuildVersionTests(PostgresFixture postgres)
{
    private const string NewerMigration = "29990101000000_AddSomethingNewer";

    [Fact]
    public void A_build_with_no_release_number_reports_the_project_files_number_and_a_short_commit()
    {
        Assert.Matches(@"^\d+\.\d+\.\d+-dev\+[0-9a-f]{7}$", BuildVersion.Current);
    }

    [Fact]
    public async Task The_api_logs_its_version_when_it_starts()
    {
        CapturingLoggerProvider logs = new();
        await using KapwaApiFactory factory = new(await postgres.CreateEmptyDatabaseAsync()) { LoggerProvider = logs };
        using HttpClient client = factory.CreateClient();

        Assert.Single(
            logs.Entries,
            e => e.Level == LogLevel.Information && e.Message == $"Kapwa {BuildVersion.Current} is starting.");
    }

    [Theory]
    [InlineData(UserRole.Admin)]
    [InlineData(UserRole.Editor)]
    [InlineData(UserRole.Viewer)]
    [InlineData(UserRole.None)]
    public async Task A_signed_in_user_is_told_the_version_with_who_they_are(UserRole role)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using KapwaApiFactory factory = new(await postgres.CreateEmptyDatabaseAsync());
        (_, User user) = await TestTokens.MintAsync(factory, role: role);
        using HttpClient client = await WebTestClient.SignedInAsync(factory, user.Id);

        JsonElement me = await WebTestClient.GetOkAsync(client, "/api/auth/me", ct);

        Assert.Equal(BuildVersion.Current, me.GetProperty("version").GetString());
    }

    [Fact]
    public async Task A_visitor_is_not_told_the_version()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using KapwaApiFactory factory = new(await postgres.CreateEmptyDatabaseAsync());
        using HttpClient client = factory.CreateClient();

        HttpResponseMessage me = await client.GetAsync("/api/auth/me", ct);
        HttpResponseMessage access = await client.GetAsync("/api/access", ct);

        Assert.Equal(HttpStatusCode.Unauthorized, me.StatusCode);
        Assert.DoesNotContain("version", await access.Content.ReadAsStringAsync(ct), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Starting_on_a_database_a_newer_build_migrated_fails_and_leaves_the_database_as_it_was()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        TestDatabase database = await postgres.CreateMigratedDatabaseAsync();
        await using (KapwaDbContext db = database.CreateDbContext())
        {
            await db.Database.ExecuteSqlAsync(
                $"INSERT INTO \"__EFMigrationsHistory\" (\"MigrationId\", \"ProductVersion\") VALUES ({NewerMigration}, '99.0.0')", ct);
        }

        List<string> before = await ReadHistoryAsync(database, ct);
        await using KapwaApiFactory factory = new(database.ConnectionString);

        InvalidOperationException error = Assert.Throws<InvalidOperationException>(() => factory.CreateClient());

        Assert.Contains("This database was migrated by a newer Kapwa", error.Message);
        Assert.Contains(NewerMigration, error.Message);
        Assert.Equal(before, await ReadHistoryAsync(database, ct));
    }

    private static async Task<List<string>> ReadHistoryAsync(TestDatabase database, CancellationToken ct)
    {
        await using KapwaDbContext db = database.CreateDbContext();
        return [.. await db.Database.GetAppliedMigrationsAsync(ct)];
    }
}

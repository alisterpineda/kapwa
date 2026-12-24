using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

using Kapwa.Core.Issues;
using Kapwa.Core.Model;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

using Npgsql;

using Xunit;

using static Kapwa.Tests.Integration.Support.LivingSettings;

namespace Kapwa.Tests.Integration.Host;

public class IssueWorkerTests(PostgresFixture postgres)
{
    [Fact]
    public async Task A_contradiction_is_listed_soon_after_the_write_and_gone_soon_after_its_correction()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using KapwaApiFactory factory = new(await postgres.CreateEmptyDatabaseAsync()) { ChecksIssues = true };
        using HttpClient web = await SignedInAsync(factory, UserRole.Editor);

        // The check made at startup is over before anything is written, so only the writes can bring another.
        await factory.IssuesCoveredAsync(ct);
        Guid baptism = await ContradictionAsync(web, "Pedro Reyes", ct);
        await ListedAsync(web, ["fact_before_birth"], "The contradiction written was not listed.", ct);

        await factory.IssuesCoveredAsync(ct);
        HttpResponseMessage corrected = await WebTestClient.SendJsonAsync(
            web, HttpMethod.Put, $"/api/facts/{baptism}", new { value = (string?)null, date = "1893", placeId = (Guid?)null }, ct);
        Assert.Equal(HttpStatusCode.NoContent, corrected.StatusCode);
        await ListedAsync(web, [], "The corrected contradiction stayed listed.", ct);
    }

    [Fact]
    public async Task A_check_runs_at_startup_and_after_a_change_to_the_access_settings()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        Guid adminId;
        await using (KapwaApiFactory writer = new(connectionString))
        {
            (_, User admin) = await TestTokens.MintAsync(writer, role: UserRole.Admin);
            adminId = admin.Id;
            using HttpClient web = await WebTestClient.SignedInAsync(writer, adminId);
            await SetVisitorsAsync(web, Audience("visible"), ct);
            await ContradictionAsync(web, "Pedro Reyes", ct);
            await CiteLivingPersonAsync(web, ct);
            await ListedAsync(web, [], "A host that makes no checks listed an issue.", ct);
        }

        await using KapwaApiFactory factory = new(connectionString) { ChecksIssues = true };
        using HttpClient adminWeb = await WebTestClient.SignedInAsync(factory, adminId);
        await ListedAsync(adminWeb, ["fact_before_birth"], "The check at startup listed nothing.", ct);

        await factory.IssuesCoveredAsync(ct);
        await SetVisitorsAsync(adminWeb, Audience("masked"), ct);
        await ListedAsync(
            adminWeb, ["citation_about_living", "fact_before_birth"], "Masking visitors did not bring a check.", ct);
    }

    [Fact]
    public async Task Dismissing_and_restoring_ask_for_no_check_and_making_private_does()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using KapwaApiFactory factory = new(await postgres.CreateEmptyDatabaseAsync()) { ChecksIssues = true };
        using HttpClient web = await SignedInAsync(factory, UserRole.Editor);
        await CiteLivingPersonAsync(web, ct);
        await ListedAsync(web, ["citation_about_living"], "The citation about a living person was not listed.", ct);
        await factory.IssuesCoveredAsync(ct);

        IssueCheckLoop loop = factory.Services.GetRequiredService<IssueCheckLoop>();
        JsonElement issue = Assert.Single(await IssuesAsync(web, ct));
        string key = issue.GetProperty("key").GetString()!;

        async Task ActAsync(string action, object body)
        {
            HttpResponseMessage answer = await WebTestClient.SendJsonAsync(web, HttpMethod.Post, $"/api/issues/{action}", body, ct);
            Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
            Assert.Equal(1, (await answer.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("count").GetInt32());
        }

        await ActAsync("dismiss", new { issues = new[] { new { key, fingerprint = issue.GetProperty("fingerprint").GetString() } } });
        Assert.False(loop.IsBehind);
        await ActAsync("restore", new { keys = new[] { key } });
        Assert.False(loop.IsBehind);
        await ActAsync("make-private", new { keys = new[] { key } });
        Assert.True(loop.IsBehind);
    }

    [Fact]
    public async Task A_write_is_not_held_up_by_a_running_check()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        using HttpClient web = await SignedInAsync(factory, UserRole.Editor);

        Task<bool> check;
        await using (NpgsqlConnection holder = new(connectionString))
        {
            await holder.OpenAsync(ct);

            // Disposing the transaction releases the lock, also when an assertion below fails.
            await using NpgsqlTransaction transaction = await holder.BeginTransactionAsync(ct);
            await using NpgsqlCommand hold = new("""LOCK TABLE "Issues" IN ACCESS EXCLUSIVE MODE""", holder, transaction);
            await hold.ExecuteNonQueryAsync(ct);

            check = factory.CheckIssuesAsync(ct);
            TestDb db = new(connectionString);
            await Eventually.TrueAsync(
                async () => await db.CountWaitingLocksAsync("relation", ct) > 0,
                "The check did not come to wait for the locked table.",
                ct);

            HttpResponseMessage written = await WebTestClient
                .SendJsonAsync(web, HttpMethod.Post, "/api/persons", new { nameAsWritten = "Ana Reyes" }, ct)
                .WaitAsync(TimeSpan.FromSeconds(10), ct);
            Assert.Equal(HttpStatusCode.OK, written.StatusCode);
            Assert.False(check.IsCompleted);
        }

        await check.WaitAsync(TimeSpan.FromSeconds(20), ct);
    }

    [Fact]
    public async Task A_failed_check_is_logged_and_tried_again_and_the_last_list_stays_readable()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        CapturingLoggerProvider logs = new();
        await using KapwaApiFactory factory = new(connectionString) { ChecksIssues = true, LoggerProvider = logs };
        using HttpClient web = await SignedInAsync(factory, UserRole.Editor);
        await ContradictionAsync(web, "Pedro Reyes", ct);
        await ListedAsync(web, ["fact_before_birth"], "The first contradiction was not listed.", ct);
        await factory.IssuesCoveredAsync(ct);

        // With a table out of the way that the check reads, and the writes and the list below do not, every check fails.
        TestDb db = new(connectionString);
        await db.ExecuteAsync("""ALTER TABLE "CitationHoldings" RENAME TO "CitationHoldingsAway" """, ct);
        await ContradictionAsync(web, "Juan Cruz", ct);
        await Eventually.TrueAsync(
            () => Task.FromResult(logs.Entries.Any(e => e.Level == LogLevel.Error && e.Category.EndsWith(".IssueWorker", StringComparison.Ordinal))),
            "The failed check was not logged.",
            ct);
        Assert.Equal(["fact_before_birth"], await KindsAsync(web, ct));

        await db.ExecuteAsync("""ALTER TABLE "CitationHoldingsAway" RENAME TO "CitationHoldings" """, ct);
        await ListedAsync(web, ["fact_before_birth", "fact_before_birth"], "The check was not tried again.", ct);
    }

    private static async Task<HttpClient> SignedInAsync(KapwaApiFactory factory, UserRole role)
    {
        (_, User user) = await TestTokens.MintAsync(factory, role: role);
        return await WebTestClient.SignedInAsync(factory, user.Id);
    }

    // A dead person with a baptism dated before their birth, and gives the baptism's ID.
    private static async Task<Guid> ContradictionAsync(HttpClient web, string name, CancellationToken ct)
    {
        Guid person = await WebTestClient.CreateAsync(web, "/api/persons", new { nameAsWritten = name }, ct);

        async Task<Guid> FactAsync(string type, string date)
        {
            HttpResponseMessage added = await WebTestClient.SendJsonAsync(
                web, HttpMethod.Post, $"/api/persons/{person}/facts", new { type, date }, ct);
            Assert.Equal(HttpStatusCode.OK, added.StatusCode);
            return (await added.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("factId").GetGuid();
        }

        await FactAsync("death", "1950");
        await FactAsync("birth", "1892");
        return await FactAsync("baptism", "1890");
    }

    // A citation that names a person with no dates, who is therefore taken to be living.
    private static async Task CiteLivingPersonAsync(HttpClient web, CancellationToken ct)
    {
        Guid ana = await WebTestClient.CreateAsync(web, "/api/persons", new { nameAsWritten = "Ana Cruz" }, ct);
        (Guid citation, _) = await WebTestClient.SaveCitationAsync(web, new { title = "Register" }, new { }, ct);
        HttpResponseMessage named = await WebTestClient.SendJsonAsync(
            web, HttpMethod.Post, $"/api/citations/{citation}/names", new { nameAsWritten = "Ana", personId = ana }, ct);
        Assert.True(named.IsSuccessStatusCode);
    }

    private static async Task<JsonElement[]> IssuesAsync(HttpClient web, CancellationToken ct) =>
        [.. (await WebTestClient.GetOkAsync(web, "/api/issues", ct)).GetProperty("results").EnumerateArray()];

    private static async Task<string[]> KindsAsync(HttpClient web, CancellationToken ct) =>
        [.. (await IssuesAsync(web, ct)).Select(i => i.GetProperty("kind").GetString()!).Order(StringComparer.Ordinal)];

    // Waits for the list to hold exactly these kinds, given in ordinal order.
    private static Task ListedAsync(HttpClient web, string[] kinds, string what, CancellationToken ct) =>
        Eventually.TrueAsync(async () => (await KindsAsync(web, ct)).SequenceEqual(kinds), what, ct);
}

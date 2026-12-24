using System.Diagnostics;
using System.Text.Json;

using Kapwa.Core;
using Kapwa.Core.Lives;
using Kapwa.Core.Model;

using Microsoft.Extensions.DependencyInjection;

using Xunit;

using static Kapwa.Tests.Integration.Support.LivingSettings;

namespace Kapwa.Tests.Integration.Rest;

// Runs after every other test and beside none, so that what it times is the check and not the load of the others.
[CollectionDefinition(nameof(IssueSpeedTests), DisableParallelization = true)]
[Collection(nameof(IssueSpeedTests))]
public class IssueSpeedTests(PostgresFixture postgres)
{
    [Fact]
    public async Task The_list_answers_within_five_seconds_on_a_large_tree()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;

        // A request on a small tree of its own first, so the timed one does not pay for starting the code up.
        await TimeListAsync(people: 40);
        (TimeSpan elapsed, int total) = await TimeListAsync(people: 20_000);

        Assert.True(total > 0);
        Assert.True(elapsed < TimeSpan.FromSeconds(5), $"The check and the list took {elapsed.TotalSeconds:F1} s.");

        async Task<(TimeSpan Elapsed, int Total)> TimeListAsync(int people)
        {
            string connectionString = await postgres.CreateEmptyDatabaseAsync();
            await using KapwaApiFactory factory = new(connectionString);
            (_, User admin) = await TestTokens.MintAsync(factory, role: UserRole.Admin);
            using HttpClient web = await WebTestClient.SignedInAsync(factory, admin.Id);
            await SetVisitorsAsync(web, Audience("masked"), ct);
            TestDb db = new(connectionString);
            await FillAsync(db, people, ct);

            // The rows went in beside the app's own writes, which are what keep the stored lives in line with the tree.
            await using (AsyncServiceScope scope = factory.Services.CreateAsyncScope())
            {
                await PersonLifeRefresh.RunAsync(scope.ServiceProvider.GetRequiredService<KapwaDbContext>(), ct);
            }

            await db.ExecuteAsync("ANALYZE", ct);

            // The first check stores every issue, once. The timed one reads and compares the whole tree, as each later check does.
            await factory.CheckIssuesAsync(ct);

            Stopwatch watch = Stopwatch.StartNew();
            Assert.False(await factory.CheckIssuesAsync(ct));
            JsonElement list = await WebTestClient.GetOkAsync(web, "/api/issues", ct);
            return (watch.Elapsed, list.GetProperty("total").GetInt32());
        }
    }

    // Fills a tree with so many people, half of them living: two facts each, a child for all but the last born, and a citation of
    // its own source for every second person, which names two people, backs a fact and writes a living person's full name in its notes.
    private static async Task FillAsync(TestDb db, int people, CancellationToken ct)
    {
        int living = people / 2;
        int citations = people / 2;

        // The ID of the nth row of a table, from a digit that tells the tables apart.
        static string Id(int table, string n) => $"('0000000{table}-0000-0000-0000-' || lpad(({n})::text, 12, '0'))::uuid";
        static string Name(string n) => $"'Ana' || ({n}) || ' Reyes' || (({n}) % 500)";
        static string Rows(int count) => $"FROM generate_series(1, {count}) AS n";

        // The first half are born lately and have a residence; the rest were born long ago and have died.
        string born = $"(CASE WHEN n <= {living} THEN 1950 + n % 60 ELSE 1800 + n % 100 END)";

        string[] statements =
        [
            $"""INSERT INTO "Persons" ("Id", "Version", "CreatedAt", "Sex") SELECT {Id(1, "n")}, 1, now(), 'unknown' {Rows(people)}""",
            $"""
            INSERT INTO "PersonNames" ("Id", "Version", "CreatedAt", "PersonId", "NameAsWritten", "Order", "SortKey", "SearchText")
            SELECT {Id(2, "n")}, 1, now(), {Id(1, "n")}, {Name("n")}, 0, lower({Name("n")}), lower({Name("n")}) {Rows(people)}
            """,
            $"""
            INSERT INTO "NameParts" ("Id", "Version", "CreatedAt", "PersonNameId", "Position", "Type", "Value", "SearchText")
            SELECT {Id(3, "n * 2 + part")}, 1, now(), {Id(2, "n")}, part,
                CASE part WHEN 0 THEN 'given' ELSE 'surname' END,
                CASE part WHEN 0 THEN 'Ana' || n ELSE 'Reyes' || (n % 500) END,
                CASE part WHEN 0 THEN 'ana' || n ELSE 'reyes' || (n % 500) END
            {Rows(people)}, generate_series(0, 1) AS part
            """,
            $"""
            INSERT INTO "Facts" ("Id", "Version", "CreatedAt", "Type", "Date", "SortDate", "DateQualifier", "Calendar", "Order")
            SELECT {Id(4, "n")}, 1, now(), 'birth', {born}::text, make_date({born}, 1, 1), 'exact', 'gregorian', 0 {Rows(people)}
            UNION ALL
            SELECT {Id(4, $"{people} + n")}, 1, now(), CASE WHEN n <= {living} THEN 'residence' ELSE 'death' END,
                ({born} + 40)::text, make_date({born} + 40, 1, 1), 'exact', 'gregorian', 0 {Rows(people)}
            """,
            $"""
            INSERT INTO "FactParticipants" ("Id", "Version", "CreatedAt", "FactId", "PersonId", "Role")
            SELECT {Id(5, "n")}, 1, now(), {Id(4, "n")}, {Id(1, "n")}, 'child' {Rows(people)}
            UNION ALL
            SELECT {Id(5, $"{people} + n")}, 1, now(), {Id(4, $"{people} + n")}, {Id(1, "n")}, 'subject' {Rows(people)}
            """,
            $"""
            INSERT INTO "Relationships" ("Id", "Version", "CreatedAt", "FromPersonId", "ToPersonId", "RelationshipType", "Order")
            SELECT {Id(6, "n")}, 1, now(), {Id(1, "n")}, {Id(1, "n + 31")}, 'birth', 0 {Rows(people - 31)}
            """,
            $"""
            INSERT INTO "Sources" ("Id", "Version", "CreatedAt", "Title", "Calendar", "SearchText")
            SELECT {Id(7, "n")}, 1, now(), 'Register ' || n, 'gregorian', 'register ' || n {Rows(citations)}
            """,
            $"""
            INSERT INTO "Citations" ("Id", "Version", "CreatedAt", "SourceId", "Locator", "Notes", "Calendar", "TranscriptionRevision", "TranscriptionSearchText")
            SELECT {Id(8, "n")}, 1, now(), {Id(7, "n")}, 'no. ' || n, 'Told by ' || {Name($"1 + n % {living}")} || ' at the house.',
                'gregorian', 0, ''
            {Rows(citations)}
            """,
            $"""
            INSERT INTO "CitationNames" ("Id", "Version", "CreatedAt", "CitationId", "Position", "NameAsWritten", "PersonId", "SearchText")
            SELECT {Id(9, "n * 2 + at")}, 1, now(), {Id(8, "n")}, at, 'A name', {Id(1, $"1 + (n * 2 + at) % {people}")}, 'a name'
            {Rows(citations)}, generate_series(0, 1) AS at
            """,
            $"""
            INSERT INTO "CitationLinks" ("Id", "Version", "CreatedAt", "CitationId", "Position", "FactId", "CreatedTarget")
            SELECT {Id(1, "n")}, 1, now(), {Id(8, "n")}, 0, {Id(4, $"1 + (n * 3) % {people * 2}")}, false {Rows(citations)}
            """,
        ];
        foreach (string statement in statements)
        {
            await db.ExecuteAsync(statement, ct);
        }
    }
}

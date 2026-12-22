using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

using Kapwa.Core;
using Kapwa.Core.Model;
using Kapwa.Core.Services;
using Kapwa.Core.Writes;

using Microsoft.Extensions.DependencyInjection;

using Xunit;

using static Kapwa.Tests.Integration.Support.LivingSettings;

namespace Kapwa.Tests.Integration.Rest;

public class ResearchNoteListTests(PostgresFixture postgres)
{
    [Fact]
    public async Task The_list_searches_filters_sorts_and_pages_notes_and_counts_only_those_the_reader_may_see()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User editor) = await TestTokens.MintAsync(factory, role: UserRole.Editor);
        (_, User admin) = await TestTokens.MintAsync(factory, role: UserRole.Admin);
        (_, User viewer) = await TestTokens.MintAsync(factory, role: UserRole.Viewer);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, editor.Id);
        using HttpClient adminWeb = await WebTestClient.SignedInAsync(factory, admin.Id);
        using HttpClient viewerWeb = await WebTestClient.SignedInAsync(factory, viewer.Id);
        Seed seed = await SeedAsync(factory, editor, ct);

        // Added in this order; by title they read third, first, second, and by date second, first.
        Guid first = await WebTestClient.CreateAsync(
            web,
            "/api/research-notes",
            new
            {
                title = "Baptism of Ana",
                date = "1900",
                state = "open",
                links = new object[] { new { factId = seed.Fact }, new { citationId = seed.Citation } },
            },
            ct);
        Guid second = await WebTestClient.CreateAsync(
            web,
            "/api/research-notes",
            new
            {
                title = "Cruz parents",
                date = "1890",
                state = "closed",
                links = new object[] { new { relationshipId = seed.Relationship }, new { sourceId = seed.Source } },
            },
            ct);
        Guid third = await WebTestClient.CreateAsync(
            web,
            "/api/research-notes",
            new
            {
                title = "Archive visit",
                text = "Searched the Peñaranda register.",
                links = new object[] { new { personId = seed.Living }, new { repositoryId = seed.Repository } },
            },
            ct);

        Task<JsonElement> ListAsync(HttpClient client, string query) =>
            WebTestClient.GetOkAsync(client, $"/api/research-notes/list?{query}", ct);

        static Guid[] Ids(JsonElement list) =>
            list.GetProperty("results").EnumerateArray().Select(r => r.GetProperty("id").GetGuid()).ToArray();

        static Guid[] IdsIn(JsonElement row, string property) =>
            row.GetProperty(property).EnumerateArray().Select(i => i.GetGuid()).ToArray();

        async Task AssertFindsAsync(string query, params Guid[] expected)
        {
            JsonElement list = await ListAsync(web, query);
            Assert.Equal(expected, Ids(list));
            Assert.Equal(expected.Length, list.GetProperty("total").GetInt32());
        }

        JsonElement all = await ListAsync(web, "");
        Assert.Equal([third, second, first], Ids(all));
        Assert.Equal(3, all.GetProperty("total").GetInt32());
        Assert.Equal(1, all.GetProperty("page").GetInt32());
        Assert.Equal(50, all.GetProperty("pageSize").GetInt32());

        JsonElement row = all.GetProperty("results")[2];
        Assert.Equal("Baptism of Ana", row.GetProperty("untrusted").GetProperty("title").GetString());
        Assert.Equal("open", row.GetProperty("state").GetString());
        Assert.Equal("1900", row.GetProperty("date").GetString());
        Assert.NotEqual(default, row.GetProperty("addedAt").GetDateTimeOffset());
        Assert.Equal([seed.Fact], IdsIn(row, "factIds"));
        Assert.Empty(IdsIn(row, "relationshipIds"));
        Assert.Equal([seed.Relationship], IdsIn(all.GetProperty("results")[1], "relationshipIds"));

        // Sorting; the undated note is last by date in both directions.
        await AssertFindsAsync("sort=added&dir=asc", first, second, third);
        await AssertFindsAsync("sort=title", third, first, second);
        await AssertFindsAsync("sort=title&dir=desc", second, first, third);
        await AssertFindsAsync("sort=date", second, first, third);
        await AssertFindsAsync("sort=date&dir=desc", first, second, third);

        // Searching by title and by text.
        await AssertFindsAsync("q=penaranda", third);
        await AssertFindsAsync("q=parents", second);

        // Filters.
        await AssertFindsAsync("state=open,none", third, first);
        await AssertFindsAsync("state=closed", second);
        await AssertFindsAsync($"personId={seed.Child}", second, first);
        await AssertFindsAsync($"personId={seed.Parent}", second);
        await AssertFindsAsync($"personId={seed.Living}", third);
        await AssertFindsAsync($"citationId={seed.Citation}", first);
        await AssertFindsAsync($"sourceId={seed.Source}", second);
        await AssertFindsAsync($"repositoryId={seed.Repository}", third);

        // Paging.
        foreach ((string query, Guid[] expected) in new (string, Guid[])[]
        {
            ("pageSize=2", [third, second]),
            ("pageSize=2&page=2", [first]),
        })
        {
            JsonElement page = await ListAsync(web, query);
            Assert.Equal(expected, Ids(page));
            Assert.Equal(3, page.GetProperty("total").GetInt32());
        }

        foreach (string bad in new[]
        {
            "state=done", "sort=bad", "sourceId=x", $"personId={seed.Child}&personId={seed.Parent}", "page=0", "pageSize=201",
        })
        {
            HttpResponseMessage refused = await web.GetAsync($"/api/research-notes/list?{bad}", ct);
            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
            Assert.Equal("invalid_value", (await refused.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString());
        }

        // A viewer from whom living people are masked neither counts nor finds the note that links to one.
        Assert.Equal(HttpStatusCode.NoContent, (await PutLivingAsync(adminWeb, Audience("visible"), Audience("masked"), ct)).StatusCode);

        JsonElement seen = await ListAsync(viewerWeb, "");
        Assert.Equal([second, first], Ids(seen));
        Assert.Equal(2, seen.GetProperty("total").GetInt32());
        foreach (string query in new[] { "q=penaranda", $"personId={seed.Living}", $"repositoryId={seed.Repository}" })
        {
            Assert.Equal(0, (await ListAsync(viewerWeb, query)).GetProperty("total").GetInt32());
        }

        Assert.Equal(3, (await ListAsync(web, "")).GetProperty("total").GetInt32());
    }

    // A parent and a child who have died, the child's occupation, the relationship between them, a citation naming the
    // child, its source, a repository and one living person.
    private sealed record Seed(
        Guid Parent, Guid Child, Guid Living, Guid Fact, Guid Relationship, Guid Citation, Guid Source, Guid Repository);

    private static async Task<Seed> SeedAsync(KapwaApiFactory factory, User editor, CancellationToken ct)
    {
        await using AsyncServiceScope scope = factory.Services.CreateAsyncScope();
        IServiceProvider services = scope.ServiceProvider;
        Actor actor = new(editor.Id, editor.UserName!, "test");
        TestCreates creates = new(services);
        Guid parent = (await creates.PersonAsync(actor, new NewPerson("Jose Cruz", "male"), ct)).PersonId;
        Guid child = (await creates.PersonAsync(actor, new NewPerson("Ana Cruz", "female"), ct)).PersonId;
        Guid living = (await creates.PersonAsync(actor, new NewPerson("Maria Santos", "female"), ct)).PersonId;
        foreach (Guid dead in new[] { parent, child })
        {
            await creates.FactAsync(actor, new NewFact("death", [new NewFactParticipant(dead, "subject")], Date: "1950"), ct);
        }

        await creates.FactAsync(actor, new NewFact("birth", [new NewFactParticipant(living, "child")], Date: "1975"), ct);
        Guid fact = (await creates.FactAsync(
            actor, new NewFact("occupation", [new NewFactParticipant(child, "subject")], Value: "Weaver"), ct)).FactId;
        Guid relationship = (await creates.RelationshipAsync(actor, new NewRelationship(parent, child), ct)).RelationshipId;
        Guid citation = Guid.Empty;
        Guid source = Guid.Empty;
        Guid repository = Guid.Empty;
        await TestWrites.RunAsync(
            services,
            actor,
            async (writes, token) =>
            {
                repository = await writes.CreateRepositoryAsync("Parish archive", null, null, token);
                source = await writes.CreateSourceAsync("Baptism register", null, null, token);
                citation = await writes.CreateCitationAsync(source, new CitationValues("no. 1", null, "1875", null), token);
                await writes.CreateCitationNameAsync(citation, 0, "Ana Cruz", null, null, child, token);
            },
            ct);
        return new Seed(parent, child, living, fact, relationship, citation, source, repository);
    }
}

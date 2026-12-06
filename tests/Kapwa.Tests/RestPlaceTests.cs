using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

using Kapwa.Core;
using Kapwa.Core.Batches;
using Kapwa.Core.Model;

using Microsoft.Extensions.DependencyInjection;

using ModelContextProtocol.Client;

using Xunit;

namespace Kapwa.Tests;

public class RestPlaceTests(PostgresFixture postgres)
{
    [Fact]
    public async Task A_place_is_created_renamed_and_moved_and_cannot_be_put_under_itself()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, User user, _) = await TestTokens.MintAsync(factory, TokenScope.ReadWrite);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);

        Task<HttpResponseMessage> SendAsync(HttpMethod method, string url, object? body = null) => WebTestClient.SendJsonAsync(web, method, url, body, ct);
        Task<JsonElement> PlaceAsync(Guid id) => WebTestClient.GetOkAsync(web, $"/api/places/{id}", ct);
        async Task<Guid> CreateAsync(string name, Guid? parent = null)
        {
            HttpResponseMessage created = await SendAsync(HttpMethod.Post, "/api/places", new { name, parentPlaceId = parent });
            Assert.Equal(HttpStatusCode.OK, created.StatusCode);
            return (await created.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("id").GetGuid();
        }

        static string[] Names(JsonElement list) => list.EnumerateArray().Select(p => p.GetProperty("untrusted").GetProperty("name").GetString()!).ToArray();
        async Task<string[]> SearchAsync(string q) =>
            (await WebTestClient.GetOkAsync(web, $"/api/search?kind=place&q={q}", ct)).GetProperty("results").EnumerateArray()
                .Select(h => h.GetProperty("untrusted").GetProperty("nameAsWritten").GetString()!).ToArray();

        Guid bohol = await CreateAsync("Bohol");
        Guid maribojoc = await CreateAsync("Maribojoc", bohol);
        Guid jandig = await CreateAsync("Jandig", maribojoc);

        JsonElement jandigPage = await PlaceAsync(jandig);
        Assert.Equal("Jandig", jandigPage.GetProperty("untrusted").GetProperty("name").GetString());
        Assert.Equal(["Maribojoc", "Bohol"], Names(jandigPage.GetProperty("ancestors")));
        Assert.Empty(jandigPage.GetProperty("children").EnumerateArray());
        Assert.Equal(0, jandigPage.GetProperty("factCount").GetInt32());

        JsonElement boholPage = await PlaceAsync(bohol);
        Assert.Empty(boholPage.GetProperty("ancestors").EnumerateArray());
        Assert.Equal(["Maribojoc"], Names(boholPage.GetProperty("children")));

        // A rename reads back and is the name the search finds.
        Assert.Equal(HttpStatusCode.NoContent, (await SendAsync(HttpMethod.Put, $"/api/places/{maribojoc}", new { name = "Loon", parentPlaceId = bohol })).StatusCode);
        Assert.Equal("Loon", (await PlaceAsync(maribojoc)).GetProperty("untrusted").GetProperty("name").GetString());
        Assert.Equal(["Loon"], await SearchAsync("loon"));
        Assert.Empty(await SearchAsync("maribojoc"));

        // A move under another parent.
        Assert.Equal(HttpStatusCode.NoContent, (await SendAsync(HttpMethod.Put, $"/api/places/{jandig}", new { name = "Jandig", parentPlaceId = bohol })).StatusCode);
        Assert.Equal(["Jandig", "Loon"], Names((await PlaceAsync(bohol)).GetProperty("children")));
        Assert.Empty((await PlaceAsync(maribojoc)).GetProperty("children").EnumerateArray());

        // A place cannot sit under a place below it, or under itself, and keeps no parent.
        Assert.Equal(HttpStatusCode.NoContent, (await SendAsync(HttpMethod.Put, $"/api/places/{jandig}", new { name = "Jandig", parentPlaceId = maribojoc })).StatusCode);
        foreach (Guid parent in new[] { jandig, bohol })
        {
            HttpResponseMessage refused = await SendAsync(HttpMethod.Put, $"/api/places/{bohol}", new { name = "Bohol", parentPlaceId = parent });
            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
            Assert.Equal("invalid_parent", (await refused.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString());
        }

        Assert.Empty((await PlaceAsync(bohol)).GetProperty("ancestors").EnumerateArray());

        // A place a fact uses reports the fact.
        Guid person = await McpTestClient.CreatePersonAsync(client, "Ana", ct);
        await McpTestClient.CallOkAsync(
            client,
            "create_conclusion",
            $$$"""
            {"kind": "fact", "fact": {"type": "residence", "placeId": "{{{bohol}}}", "participants": [{"personId": "{{{person}}}", "role": "subject"}]}}
            """,
            ct);
        Assert.Equal(1, (await PlaceAsync(bohol)).GetProperty("factCount").GetInt32());

        // An unknown place.
        HttpResponseMessage missing = await web.GetAsync($"/api/places/{Guid.NewGuid()}", ct);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        Assert.Equal("place_not_found", (await missing.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task A_place_lists_its_facts_by_date_with_their_people_and_citations_and_counts_its_children()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, User user, _) = await TestTokens.MintAsync(factory, TokenScope.ReadWrite);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);

        await TestCitations.LoadBaptismAsync(client, ct);
        await TestCitations.LoadMarriageAsync(client, ct);

        async Task<Guid> PlaceIdAsync(string name) =>
            (await WebTestClient.GetOkAsync(web, $"/api/search?kind=place&q={name}", ct)).GetProperty("results").EnumerateArray()
                .Single(h => h.GetProperty("untrusted").GetProperty("nameAsWritten").GetString() == name).GetProperty("id").GetGuid();
        Task<JsonElement> PlaceAsync(Guid id) => WebTestClient.GetOkAsync(web, $"/api/places/{id}", ct);

        Guid maribojoc = await PlaceIdAsync("Maribojoc");
        Guid jandig = await PlaceIdAsync("Jandig");

        // A baptism at Maribojoc with a child and, as only a parent, someone else: a second participant on a baptism takes a raw batch.
        Guid baptised;
        Guid onlyParent;
        using (IServiceScope scope = factory.Services.CreateScope())
        {
            Actor actor = await TestActors.ReadWriteAsync(scope.ServiceProvider, user.UserName!, ct);
            BatchExecutor executor = scope.ServiceProvider.GetRequiredService<BatchExecutor>();
            BatchResult batch = await executor.ExecuteAsync(
                actor,
                new BatchRequest(
                [
                    new CreatePersonOperation("child", "female", "unknown"),
                    new CreatePersonOperation("parent", "male", "unknown"),
                    new CreateFactOperation("baptism", "baptism", null, null, null, Place: new RecordRef(maribojoc, null)),
                    new CreateFactParticipantOperation(null, new RecordRef(null, "baptism"), new RecordRef(null, "child"), "child", null),
                    new CreateFactParticipantOperation(null, new RecordRef(null, "baptism"), new RecordRef(null, "parent"), "parent", null),
                ]),
                ct);
            baptised = batch.Results.Single(r => r.Ref == "child").RecordId;
            onlyParent = batch.Results.Single(r => r.Ref == "parent").RecordId;
        }

        JsonElement page = await PlaceAsync(maribojoc);
        JsonElement[] facts = page.GetProperty("facts").EnumerateArray().ToArray();
        Assert.Equal(facts.Length, page.GetProperty("factCount").GetInt32());

        static string? DateOf(JsonElement fact) => fact.TryGetProperty("date", out JsonElement d) && d.ValueKind == JsonValueKind.Object ? d.GetProperty("sortDate").GetString() : null;
        static IEnumerable<Guid> People(JsonElement fact) => fact.GetProperty("participants").EnumerateArray().Select(p => p.GetProperty("personId").GetGuid());

        JsonElement marriage = facts.Single(f => f.GetProperty("type").GetString() == "marriage");
        Assert.Equal("1914-11-17", DateOf(marriage));
        Assert.Equal(2, People(marriage).Count());
        JsonElement link = Assert.Single(marriage.GetProperty("citations").EnumerateArray());
        Assert.Equal("marriage", link.GetProperty("recordEvent").GetString());

        // By date: the dated facts in date order, then the undated ones.
        string?[] dates = facts.Select(DateOf).ToArray();
        Assert.Equal(dates.OrderBy(d => d is null).ThenBy(d => d, StringComparer.Ordinal), dates);
        int birth = Array.FindIndex(facts, f => f.GetProperty("type").GetString() == "birth");
        Assert.InRange(birth, 0, Array.IndexOf(facts, marriage) - 1);
        JsonElement[] residences = facts.Where(f => f.GetProperty("type").GetString() == "residence").ToArray();
        Assert.NotEmpty(residences);
        Assert.All(residences, r => Assert.Null(DateOf(r)));
        Assert.Contains(dates, d => d is not null);
        Assert.Equal(dates.Count(d => d is null), dates.Reverse().TakeWhile(d => d is null).Count());

        // People: everyone in a role other than parent.
        JsonElement[] others = facts.SelectMany(f => f.GetProperty("participants").EnumerateArray()).Where(p => p.GetProperty("role").GetString() != "parent").ToArray();
        HashSet<Guid> people = others.Select(p => p.GetProperty("personId").GetGuid()).ToHashSet();
        Assert.Equal(people.Count, page.GetProperty("personCount").GetInt32());
        Assert.Contains(baptised, people);
        Assert.DoesNotContain(onlyParent, people);
        Assert.True(people.Count >= 3);
        Assert.Equal(
            facts.SelectMany(f => f.GetProperty("citations").EnumerateArray()).Select(l => l.GetProperty("citationId").GetGuid()).Distinct().Count(),
            page.GetProperty("citationCount").GetInt32());
        Assert.True(page.GetProperty("citationCount").GetInt32() > 0);

        // A child place counts its own facts and people.
        JsonElement jandigPage = await PlaceAsync(jandig);
        JsonElement[] jandigFacts = jandigPage.GetProperty("facts").EnumerateArray().ToArray();
        Assert.Equal(jandigFacts.Length, jandigPage.GetProperty("factCount").GetInt32());
        Assert.NotEmpty(jandigFacts);
        JsonElement child = page.GetProperty("children").EnumerateArray().Single(c => c.GetProperty("id").GetGuid() == jandig);
        Assert.Equal(jandigFacts.Length, child.GetProperty("factCount").GetInt32());
        Assert.Equal(jandigPage.GetProperty("personCount").GetInt32(), child.GetProperty("personCount").GetInt32());
    }
}
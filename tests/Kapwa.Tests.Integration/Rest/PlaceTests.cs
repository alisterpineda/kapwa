using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

using Kapwa.Core;
using Kapwa.Core.Model;
using Kapwa.Core.Services;

using Microsoft.Extensions.DependencyInjection;

using ModelContextProtocol.Client;

using Xunit;

using static Kapwa.Tests.Integration.Support.LivingSettings;
using static Kapwa.Tests.Integration.Support.TestReads;

namespace Kapwa.Tests.Integration.Rest;

public class PlaceTests(PostgresFixture postgres)
{
    [Fact]
    public async Task A_place_is_created_renamed_and_moved_and_cannot_be_put_under_itself()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, User user) = await TestTokens.MintAsync(factory);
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
            "create_fact",
            $$$"""
            {"type": "residence", "placeId": "{{{bohol}}}", "participants": [{"personId": "{{{person}}}", "role": "subject"}]}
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
        (string token, User user) = await TestTokens.MintAsync(factory);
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
            Actor actor = await TestActors.ForUserAsync(scope.ServiceProvider, user.UserName!, ct);
            Guid childId = default;
            Guid parentId = default;
            await TestWrites.RunAsync(
                scope.ServiceProvider,
                actor,
                async (writes, token) =>
                {
                    childId = await writes.CreatePersonAsync("female", null, token);
                    parentId = await writes.CreatePersonAsync("male", null, token);
                    Guid baptism = await writes.CreateFactAsync("baptism", null, null, null, maribojoc, 0, null, token);
                    await writes.CreateFactParticipantAsync(baptism, childId, "child", null, token);
                    await writes.CreateFactParticipantAsync(baptism, parentId, "parent", null, token);
                },
                ct);
            baptised = childId;
            onlyParent = parentId;
        }

        async Task<JsonElement[]> FactsAsync(Guid id) =>
            (await WebTestClient.GetOkAsync(web, $"/api/places/{id}/facts", ct)).GetProperty("results").EnumerateArray().ToArray();

        JsonElement page = await PlaceAsync(maribojoc);
        JsonElement[] facts = await FactsAsync(maribojoc);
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
        JsonElement[] jandigFacts = await FactsAsync(jandig);
        Assert.Equal(jandigFacts.Length, jandigPage.GetProperty("factCount").GetInt32());
        Assert.NotEmpty(jandigFacts);
        JsonElement child = page.GetProperty("children").EnumerateArray().Single(c => c.GetProperty("id").GetGuid() == jandig);
        Assert.Equal(jandigFacts.Length, child.GetProperty("factCount").GetInt32());
        Assert.Equal(jandigPage.GetProperty("personCount").GetInt32(), child.GetProperty("personCount").GetInt32());
    }

    [Fact]
    public async Task A_child_place_counts_the_facts_and_people_at_every_level_below_it()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, User user) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);

        Task<Guid> CreateAsync(string name, Guid? parent = null) => WebTestClient.CreateAsync(web, "/api/places", new { name, parentPlaceId = parent }, ct);
        Guid bohol = await CreateAsync("Bohol");
        Guid maribojoc = await CreateAsync("Maribojoc", bohol);
        Guid jandig = await CreateAsync("Jandig", maribojoc);
        Guid tinago = await CreateAsync("Tinago", jandig);
        Guid loon = await CreateAsync("Loon", bohol);
        Guid ana = await McpTestClient.CreatePersonAsync(client, "Ana", ct);
        Guid pedro = await McpTestClient.CreatePersonAsync(client, "Pedro", ct);
        using (IServiceScope scope = factory.Services.CreateScope())
        {
            Actor actor = await TestActors.ForUserAsync(scope.ServiceProvider, user.UserName!, ct);
            TestCreates creates = new(scope.ServiceProvider);
            foreach ((Guid person, Guid place) in new[] { (ana, maribojoc), (ana, jandig), (pedro, tinago) })
            {
                await creates.FactAsync(actor, new NewFact("residence", [new NewFactParticipant(person, "subject")], PlaceId: place), ct);
            }
        }

        static (int Facts, int People) Counts(JsonElement place) => (place.GetProperty("factCount").GetInt32(), place.GetProperty("personCount").GetInt32());
        static Dictionary<Guid, (int Facts, int People)> Children(JsonElement page) =>
            page.GetProperty("children").EnumerateArray().ToDictionary(c => c.GetProperty("id").GetGuid(), Counts);

        JsonElement boholPage = await WebTestClient.GetOkAsync(web, $"/api/places/{bohol}", ct);
        Assert.Equal((3, 2), Children(boholPage)[maribojoc]);
        Assert.Equal((0, 0), Children(boholPage)[loon]);
        Assert.Equal(0, boholPage.GetProperty("factCount").GetInt32());
        Assert.Equal((2, 2), Children(await WebTestClient.GetOkAsync(web, $"/api/places/{maribojoc}", ct))[jandig]);

        JsonElement read = await McpTestClient.CallOkAsync(client, "get_place", $$$"""{"placeId": "{{{bohol}}}"}""", ct);
        Assert.Equal((3, 2), Children(read)[maribojoc]);
        Assert.Equal((0, 0), Children(read)[loon]);
        Assert.Empty(read.GetProperty("facts").EnumerateArray());

        // The Places list counts each place's own.
        JsonElement listed = (await WebTestClient.GetOkAsync(web, "/api/places/list", ct)).GetProperty("results").EnumerateArray()
            .Single(r => r.GetProperty("id").GetGuid() == maribojoc);
        Assert.Equal((1, 1), Counts(listed));
    }

    [Fact]
    public async Task A_typed_path_reads_against_the_tree_and_its_new_places_are_created_in_one_write()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User user) = await TestTokens.MintAsync(factory);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);

        Task<Guid> CreateAsync(string name, Guid? parent = null) => WebTestClient.CreateAsync(web, "/api/places", new { name, parentPlaceId = parent }, ct);
        static void Reads((Guid? Id, string[] PlaceNames, string[] NewNames) match, Guid? id, string[] placeNames, string[] newNames)
        {
            Assert.Equal(id, match.Id);
            Assert.Equal(placeNames, match.PlaceNames);
            Assert.Equal(newNames, match.NewNames);
        }

        static string[] Strings(JsonElement list) => list.EnumerateArray().Select(n => n.GetString()!).ToArray();
        async Task<(Guid? Id, string[] PlaceNames, string[] NewNames)[]> MatchAsync(string q) =>
            (await WebTestClient.GetOkAsync(web, $"/api/places/match?q={Uri.EscapeDataString(q)}", ct)).GetProperty("matches").EnumerateArray()
                .Select(m => (
                    m.GetProperty("placeId").ValueKind == JsonValueKind.Null ? (Guid?)null : m.GetProperty("placeId").GetGuid(),
                    Strings(m.GetProperty("untrusted").GetProperty("placeNames")),
                    Strings(m.GetProperty("untrusted").GetProperty("newNames"))))
                .ToArray();

        Guid philippines = await CreateAsync("Philippines");
        Guid bohol = await CreateAsync("Bohol", philippines);
        Guid maribojoc = await CreateAsync("Maribojoc", bohol);
        Guid cebu = await CreateAsync("Cebu", philippines);
        Guid otherSanIsidro = await CreateAsync("San Isidro", cebu);
        Guid sanIsidro = await CreateAsync("San Isidro", bohol);

        // A place found by name carries the names of the places it sits in, so two of one name can be told apart.
        JsonElement found = await WebTestClient.GetOkAsync(web, "/api/search?kind=place&q=san%20isidro", ct);
        Dictionary<Guid, string[]> above = found.GetProperty("results").EnumerateArray()
            .ToDictionary(h => h.GetProperty("id").GetGuid(), h => Strings(h.GetProperty("untrusted").GetProperty("parentNames")));
        Assert.Equal(["Bohol", "Philippines"], above[sanIsidro]);
        Assert.Equal(["Cebu", "Philippines"], above[otherSanIsidro]);
        JsonElement top = (await WebTestClient.GetOkAsync(web, "/api/search?kind=place&q=philippines", ct)).GetProperty("results")[0];
        Assert.Empty(top.GetProperty("untrusted").GetProperty("parentNames").EnumerateArray());

        // A path whose every name exists names that place, whatever the case and accents, even with the top levels left out.
        Reads(Assert.Single(await MatchAsync("maribojóc,  BOHOL")), maribojoc, ["Maribojoc", "Bohol", "Philippines"], []);

        // A path that runs past the tree offers to create the rest below the deepest place that exists.
        Reads(Assert.Single(await MatchAsync("Tinago, Jandig, Maribojoc, Bohol")), maribojoc, ["Maribojoc", "Bohol", "Philippines"], ["Jandig", "Tinago"]);

        // A top name held by two places gives a reading under each; one the tree does not know reads as all new.
        Assert.Equal(new[] { otherSanIsidro, sanIsidro }.Order(), (await MatchAsync("Tinago, San Isidro")).Select(m => m.Id!.Value).Order());
        Reads(Assert.Single(await MatchAsync("Tinago, Loon")), null, [], ["Loon", "Tinago"]);

        // A path with no names is refused.
        HttpResponseMessage blank = await web.GetAsync("/api/places/match?q=%20,%20", ct);
        Assert.Equal(HttpStatusCode.BadRequest, blank.StatusCode);

        // The new names are created one inside the next, and the path then names the last of them.
        Guid tinago = await WebTestClient.CreateAsync(web, "/api/places/path", new { names = new[] { "Jandig", "Tinago" }, parentPlaceId = maribojoc }, ct);
        JsonElement tinagoPage = await WebTestClient.GetOkAsync(web, $"/api/places/{tinago}", ct);
        Assert.Equal(["Jandig", "Maribojoc", "Bohol", "Philippines"], tinagoPage.GetProperty("ancestors").EnumerateArray().Select(p => p.GetProperty("untrusted").GetProperty("name").GetString()!).ToArray());
        Assert.Equal(tinago, Assert.Single(await MatchAsync("Tinago, Jandig, Maribojoc")).Id);

        // With no parent the first is created at the top; a blank or missing name, or none at all, is refused and creates nothing.
        Guid loon = await WebTestClient.CreateAsync(web, "/api/places/path", new { names = new[] { "Loon" } }, ct);
        Assert.Empty((await WebTestClient.GetOkAsync(web, $"/api/places/{loon}", ct)).GetProperty("ancestors").EnumerateArray());
        foreach (string?[] names in new[] { new[] { "Ubay", " " }, new[] { "Ubay", null }, Array.Empty<string?>() })
        {
            HttpResponseMessage refused = await WebTestClient.SendJsonAsync(web, HttpMethod.Post, "/api/places/path", new { names }, ct);
            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        }

        Assert.Empty((await WebTestClient.GetOkAsync(web, "/api/search?kind=place&q=ubay", ct)).GetProperty("results").EnumerateArray());
    }

    [Fact]
    public async Task A_typed_path_reads_alternative_names_and_lists_main_name_readings_first()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User user) = await TestTokens.MintAsync(factory);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);

        Guid bohol = await WebTestClient.CreateAsync(web, "/api/places", new { name = "Bohol" }, ct);
        Guid maribojoc = await WebTestClient.CreateAsync(web, "/api/places", new { name = "Maribojoc", parentPlaceId = bohol, alternativeNames = new[] { "Malabojoc" } }, ct);
        Guid jandig = await WebTestClient.CreateAsync(web, "/api/places", new { name = "Jandig", parentPlaceId = maribojoc }, ct);
        Guid malabojoc = await WebTestClient.CreateAsync(web, "/api/places", new { name = "Malabojoc" }, ct);

        async Task<(Guid? Id, string? WrittenAs)[]> MatchAsync(string q) =>
            (await WebTestClient.GetOkAsync(web, $"/api/places/match?q={Uri.EscapeDataString(q)}", ct)).GetProperty("matches").EnumerateArray()
                .Select(m => (
                    m.GetProperty("placeId").ValueKind == JsonValueKind.Null ? (Guid?)null : m.GetProperty("placeId").GetGuid(),
                    m.GetProperty("untrusted").GetProperty("writtenAs").GetString()))
                .ToArray();

        // A step matched through an alternative name still reaches the place, and the deepest place was matched by its main name.
        Assert.Equal([(jandig, (string?)null)], await MatchAsync("Jandig, Malabojoc"));

        // Both spellings hold: the reading matched by main names comes first though it is newer.
        Assert.Equal([(malabojoc, (string?)null), (maribojoc, "Malabojoc")], await MatchAsync("Malabojoc"));
    }

    [Fact]
    public async Task A_place_keeps_its_other_names_in_order_and_swapping_one_with_the_main_name_is_one_write()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User user) = await TestTokens.MintAsync(factory);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);
        TestDb db = new(connectionString);

        Task<HttpResponseMessage> SendAsync(HttpMethod method, string url, object body) => WebTestClient.SendJsonAsync(web, method, url, body, ct);
        async Task<string> ReadAsync(Guid id)
        {
            JsonElement untrusted = (await WebTestClient.GetOkAsync(web, $"/api/places/{id}", ct)).GetProperty("untrusted");
            return untrusted.GetProperty("name").GetString() + ": " + string.Join(", ", untrusted.GetProperty("alternativeNames").EnumerateArray().Select(n => n.GetString()!));
        }

        Task<long> BatchesAsync() => db.CountAsync("SELECT count(DISTINCT \"BatchId\") FROM \"AuditEntries\"", ct);

        Guid place = await WebTestClient.CreateAsync(web, "/api/places", new { name = "Maribojoc", alternativeNames = new[] { "Malabojoc", " ", "Mariboxoc" } }, ct);
        Assert.Equal("Maribojoc: Malabojoc, Mariboxoc", await ReadAsync(place));

        // Two names equal ignoring case and accents are refused, on create and on update, and write nothing.
        HttpResponseMessage twice = await SendAsync(HttpMethod.Post, "/api/places", new { name = "Loon", alternativeNames = new[] { "Mariboxoc", "mariboxóc" } });
        Assert.Equal(HttpStatusCode.BadRequest, twice.StatusCode);
        Assert.Equal("duplicate_place_name", (await twice.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString());
        long before = await BatchesAsync();
        HttpResponseMessage twiceOnUpdate = await SendAsync(HttpMethod.Put, $"/api/places/{place}", new { name = "Maribojoc", alternativeNames = new[] { "A", "a" } });
        Assert.Equal("duplicate_place_name", (await twiceOnUpdate.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString());
        Assert.Equal(before, await BatchesAsync());

        // Making an alternative the main name, and the old main name an alternative, is one write.
        Assert.Equal(HttpStatusCode.NoContent, (await SendAsync(HttpMethod.Put, $"/api/places/{place}", new { name = "Malabojoc", alternativeNames = new[] { "Maribojoc", "Mariboxoc" } })).StatusCode);
        Assert.Equal("Malabojoc: Maribojoc, Mariboxoc", await ReadAsync(place));
        Assert.Equal(before + 1, await BatchesAsync());

        // No list leaves the other names as they are; an empty list removes them.
        Assert.Equal(HttpStatusCode.NoContent, (await SendAsync(HttpMethod.Put, $"/api/places/{place}", new { name = "Malabojoc" })).StatusCode);
        Assert.Equal("Malabojoc: Maribojoc, Mariboxoc", await ReadAsync(place));
        Assert.Equal(HttpStatusCode.NoContent, (await SendAsync(HttpMethod.Put, $"/api/places/{place}", new { name = "Malabojoc", alternativeNames = Array.Empty<string>() })).StatusCode);
        Assert.Equal("Malabojoc: ", await ReadAsync(place));
    }

    [Fact]
    public async Task A_place_page_counts_the_place_itself_and_everything_within_it()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, User user) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);

        Task<Guid> CreateAsync(string name, Guid? parent = null) => WebTestClient.CreateAsync(web, "/api/places", new { name, parentPlaceId = parent }, ct);
        Guid bohol = await CreateAsync("Bohol");
        Guid maribojoc = await CreateAsync("Maribojoc", bohol);
        Guid jandig = await CreateAsync("Jandig", maribojoc);
        Guid ana = await McpTestClient.CreatePersonAsync(client, "Ana", ct);
        Guid pedro = await McpTestClient.CreatePersonAsync(client, "Pedro", ct);
        List<Guid> facts = [];
        using (IServiceScope scope = factory.Services.CreateScope())
        {
            Actor actor = await TestActors.ForUserAsync(scope.ServiceProvider, user.UserName!, ct);
            TestCreates creates = new(scope.ServiceProvider);
            foreach ((Guid person, Guid place) in new[] { (ana, bohol), (ana, maribojoc), (ana, jandig), (pedro, jandig) })
            {
                facts.Add((await creates.FactAsync(actor, new NewFact("residence", [new NewFactParticipant(person, "subject")], PlaceId: place), ct)).FactId);
            }
        }

        // One citation for two of the facts within, so it counts once.
        (Guid citation, _) = await WebTestClient.SaveCitationAsync(web, new { title = "Register" }, new { }, ct);
        foreach (Guid fact in new[] { facts[1], facts[2] })
        {
            Assert.True((await WebTestClient.SendJsonAsync(web, HttpMethod.Post, $"/api/citations/{citation}/facts", new { factId = fact }, ct)).IsSuccessStatusCode);
        }

        static (int Facts, int People, int Citations) Counts(JsonElement counted) =>
            (counted.GetProperty("factCount").GetInt32(), counted.GetProperty("personCount").GetInt32(), counted.GetProperty("citationCount").GetInt32());

        JsonElement page = await WebTestClient.GetOkAsync(web, $"/api/places/{bohol}", ct);
        Assert.Equal((1, 1, 0), Counts(page));
        Assert.Equal((4, 2, 1), Counts(page.GetProperty("withPlacesWithin")));
        Assert.False(page.TryGetProperty("facts", out _));

        JsonElement read = await McpTestClient.CallOkAsync(client, "get_place", $$$"""{"placeId": "{{{bohol}}}"}""", ct);
        Assert.Equal(facts[0], Assert.Single(read.GetProperty("facts").EnumerateArray()).GetProperty("id").GetGuid());
        Assert.False(read.TryGetProperty("withPlacesWithin", out _));
    }

    [Fact]
    public async Task A_place_is_deleted_with_its_other_names_only_while_nothing_is_in_it()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, User user) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);

        Task<HttpResponseMessage> SendAsync(HttpMethod method, string url, object? body = null) => WebTestClient.SendJsonAsync(web, method, url, body, ct);
        async Task AssertInUseAsync(Guid place)
        {
            HttpResponseMessage refused = await SendAsync(HttpMethod.Delete, $"/api/places/{place}");
            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
            Assert.Equal("record_in_use", (await refused.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString());
            await WebTestClient.GetOkAsync(web, $"/api/places/{place}", ct);
        }

        Guid bohol = await WebTestClient.CreateAsync(web, "/api/places", new { name = "Bohol" }, ct);
        Guid maribojoc = await WebTestClient.CreateAsync(web, "/api/places", new { name = "Maribojoc", parentPlaceId = bohol, alternativeNames = new[] { "Malabojoc" } }, ct);
        Guid jandig = await WebTestClient.CreateAsync(web, "/api/places", new { name = "Jandig", parentPlaceId = maribojoc }, ct);
        Guid person = await McpTestClient.CreatePersonAsync(client, "Ana", ct);
        await McpTestClient.CallOkAsync(
            client,
            "create_fact",
            $$$"""
            {"type": "residence", "placeId": "{{{jandig}}}", "participants": [{"personId": "{{{person}}}", "role": "subject"}]}
            """,
            ct);

        // A place with a child place is refused, and so is one a fact is at.
        await AssertInUseAsync(maribojoc);
        await AssertInUseAsync(jandig);

        // Once the fact is elsewhere the place goes, then the one it was inside with its other name.
        Guid fact = (await WebTestClient.GetOkAsync(web, $"/api/places/{jandig}/facts", ct)).GetProperty("results")[0].GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.NoContent, (await SendAsync(HttpMethod.Put, $"/api/facts/{fact}", new { placeId = bohol })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await SendAsync(HttpMethod.Delete, $"/api/places/{jandig}")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await SendAsync(HttpMethod.Delete, $"/api/places/{maribojoc}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await web.GetAsync($"/api/places/{maribojoc}", ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await SendAsync(HttpMethod.Delete, $"/api/places/{Guid.NewGuid()}")).StatusCode);

        // Neither its name nor its other name is found any more.
        Assert.Empty((await WebTestClient.GetOkAsync(web, "/api/search?kind=place&q=malabojoc", ct)).GetProperty("results").EnumerateArray());
        Assert.Empty((await WebTestClient.GetOkAsync(web, "/api/search?kind=place&q=maribojoc", ct)).GetProperty("results").EnumerateArray());
        JsonElement mcp = await McpTestClient.SearchAsync(client, """{"kind": "place", "query": "malabojoc"}""", ct);
        Assert.Empty(mcp.GetProperty("results").EnumerateArray());
        await AssertInUseAsync(bohol);
    }

    [Fact]
    public async Task Merging_a_place_moves_its_facts_places_and_names_to_the_one_that_stays()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, User user) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);

        Task<HttpResponseMessage> MergeAsync(Guid place, Guid into) => WebTestClient.SendJsonAsync(web, HttpMethod.Post, $"/api/places/{place}/merge", new { intoPlaceId = into }, ct);
        Task<JsonElement> PlaceAsync(Guid id) => WebTestClient.GetOkAsync(web, $"/api/places/{id}", ct);
        async Task AssertRefusedAsync(Guid place, Guid into)
        {
            HttpResponseMessage refused = await MergeAsync(place, into);
            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
            Assert.Equal("invalid_merge", (await refused.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString());
        }

        Guid bohol = await WebTestClient.CreateAsync(web, "/api/places", new { name = "Bohol" }, ct);
        Guid a = await WebTestClient.CreateAsync(web, "/api/places", new { name = "Maribojoc", parentPlaceId = bohol, alternativeNames = new[] { "Mariboxoc" } }, ct);
        Guid b = await WebTestClient.CreateAsync(web, "/api/places", new { name = "Malabojoc", alternativeNames = new[] { "mariboxóc", "Maribojok" } }, ct);
        Guid jandig = await WebTestClient.CreateAsync(web, "/api/places", new { name = "Jandig", parentPlaceId = b }, ct);
        Guid person = await McpTestClient.CreatePersonAsync(client, "Ana", ct);
        await McpTestClient.CallOkAsync(
            client,
            "create_fact",
            $$$"""
            {"type": "residence", "placeId": "{{{b}}}", "participants": [{"personId": "{{{person}}}", "role": "subject"}]}
            """,
            ct);
        Guid fact = (await WebTestClient.GetOkAsync(web, $"/api/places/{b}/facts", ct)).GetProperty("results")[0].GetProperty("id").GetGuid();

        // Merging a place into itself or into one below it is refused and changes nothing.
        string before = (await PlaceAsync(a)).GetRawText();
        await AssertRefusedAsync(a, a);
        await AssertRefusedAsync(bohol, a);
        Assert.Equal(before, (await PlaceAsync(a)).GetRawText());

        Assert.Equal(HttpStatusCode.NoContent, (await MergeAsync(b, a)).StatusCode);

        JsonElement page = await PlaceAsync(a);
        Assert.Equal("Maribojoc", page.GetProperty("untrusted").GetProperty("name").GetString());
        Assert.Equal(["Mariboxoc", "Maribojok", "Malabojoc"], page.GetProperty("untrusted").GetProperty("alternativeNames").EnumerateArray().Select(n => n.GetString()!).ToArray());
        Assert.Equal(["Bohol"], page.GetProperty("ancestors").EnumerateArray().Select(p => p.GetProperty("untrusted").GetProperty("name").GetString()!).ToArray());
        Assert.Equal([jandig], page.GetProperty("children").EnumerateArray().Select(c => c.GetProperty("id").GetGuid()).ToArray());
        Assert.Equal([fact], (await WebTestClient.GetOkAsync(web, $"/api/places/{a}/facts", ct)).GetProperty("results").EnumerateArray().Select(f => f.GetProperty("id").GetGuid()).ToArray());
    }

    [Fact]
    public async Task Reading_a_merged_place_answers_with_the_place_it_was_merged_into()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User user) = await TestTokens.MintAsync(factory);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);

        Task<HttpResponseMessage> MergeAsync(Guid place, Guid into) => WebTestClient.SendJsonAsync(web, HttpMethod.Post, $"/api/places/{place}/merge", new { intoPlaceId = into }, ct);

        Guid a = await WebTestClient.CreateAsync(web, "/api/places", new { name = "Maribojoc" }, ct);
        Guid b = await WebTestClient.CreateAsync(web, "/api/places", new { name = "Malabojoc" }, ct);
        Guid c = await WebTestClient.CreateAsync(web, "/api/places", new { name = "Maribojok" }, ct);
        Assert.Equal(HttpStatusCode.NoContent, (await MergeAsync(b, a)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await MergeAsync(a, c)).StatusCode);

        HttpResponseMessage redirect = await web.GetAsync($"/api/places/{b}", ct);
        Assert.Equal(HttpStatusCode.Redirect, redirect.StatusCode);
        Assert.Equal($"/api/places/{c}", redirect.Headers.Location?.OriginalString);
        JsonElement kept = await WebTestClient.GetOkAsync(web, redirect.Headers.Location!.OriginalString, ct);
        Assert.Equal(c, kept.GetProperty("id").GetGuid());

        HttpResponseMessage unknown = await web.GetAsync($"/api/places/{Guid.NewGuid()}", ct);
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        Assert.Equal("place_not_found", (await unknown.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task A_places_notes_are_set_and_cleared_and_join_the_kept_places_notes_on_a_merge()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, User user) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);

        Task<HttpResponseMessage> PutAsync(Guid place, object body) => WebTestClient.SendJsonAsync(web, HttpMethod.Put, $"/api/places/{place}", body, ct);
        Task<HttpResponseMessage> MergeAsync(Guid place, Guid into) => WebTestClient.SendJsonAsync(web, HttpMethod.Post, $"/api/places/{place}/merge", new { intoPlaceId = into }, ct);
        async Task<string?> NotesAsync(Guid place) =>
            (await WebTestClient.GetOkAsync(web, $"/api/places/{place}", ct)).GetProperty("untrusted").GetProperty("notes").GetString();
        async Task AssertInvalidTextAsync(HttpResponseMessage refused)
        {
            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
            Assert.Equal("invalid_text", (await refused.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString());
        }

        Guid maribojoc = await WebTestClient.CreateAsync(web, "/api/places", new { name = "Maribojoc", notes = "Baptisms at the parish of San Vicente." }, ct);
        Assert.Equal("Baptisms at the parish of San Vicente.", await NotesAsync(maribojoc));

        // Notes over the limit are refused; a PUT without notes clears them.
        await AssertInvalidTextAsync(await PutAsync(maribojoc, new { name = "Maribojoc", notes = new string('x', 65_537) }));
        Assert.Equal("Baptisms at the parish of San Vicente.", await NotesAsync(maribojoc));
        Assert.Equal(HttpStatusCode.NoContent, (await PutAsync(maribojoc, new { name = "Maribojoc" })).StatusCode);
        Assert.Null(await NotesAsync(maribojoc));
        Assert.Equal(HttpStatusCode.NoContent, (await PutAsync(maribojoc, new { name = "Maribojoc", notes = "Civil records from 1885." })).StatusCode);

        // A place created through MCP carries its notes.
        JsonElement created = await McpTestClient.CallOkAsync(
            client, "create_place", """{"names": ["Malabojoc"], "notes": "An old spelling."}""", ct);
        Guid malabojoc = created.GetProperty("placeId").GetGuid();
        Assert.Equal("An old spelling.", await NotesAsync(malabojoc));

        // A merged place's notes go after the kept place's, or become them when it has none.
        Assert.Equal(HttpStatusCode.NoContent, (await MergeAsync(malabojoc, maribojoc)).StatusCode);
        Assert.Equal("Civil records from 1885.\n\nAn old spelling.", await NotesAsync(maribojoc));
        Guid loon = await WebTestClient.CreateAsync(web, "/api/places", new { name = "Loon" }, ct);
        Assert.Equal(HttpStatusCode.NoContent, (await MergeAsync(maribojoc, loon)).StatusCode);
        Assert.Equal("Civil records from 1885.\n\nAn old spelling.", await NotesAsync(loon));
        Guid plain = await WebTestClient.CreateAsync(web, "/api/places", new { name = "Tinago" }, ct);
        Assert.Equal(HttpStatusCode.NoContent, (await MergeAsync(plain, loon)).StatusCode);
        Assert.Equal("Civil records from 1885.\n\nAn old spelling.", await NotesAsync(loon));

        // Notes that are equal are kept once.
        Guid same = await WebTestClient.CreateAsync(web, "/api/places", new { name = "Lo-on", notes = "Civil records from 1885.\n\nAn old spelling." }, ct);
        Assert.Equal(HttpStatusCode.NoContent, (await MergeAsync(same, loon)).StatusCode);
        Assert.Equal("Civil records from 1885.\n\nAn old spelling.", await NotesAsync(loon));

        // Notes that would be too long together refuse the merge, which changes nothing.
        Guid full = await WebTestClient.CreateAsync(web, "/api/places", new { name = "Jandig", notes = new string('x', 65_530) }, ct);
        await AssertInvalidTextAsync(await MergeAsync(loon, full));
        Assert.Equal("Civil records from 1885.\n\nAn old spelling.", await NotesAsync(loon));
        Assert.Equal(65_530, (await NotesAsync(full))!.Length);
    }

    [Fact]
    public async Task Place_coordinates_round_trip_merge_fill_blanks_and_hide_from_masked_readers()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, User admin) = await TestTokens.MintAsync(factory, role: UserRole.Admin);
        (_, User guest) = await TestTokens.MintAsync(factory, role: UserRole.Guest);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, admin.Id);
        using HttpClient guestWeb = await WebTestClient.SignedInAsync(factory, guest.Id);
        using HttpClient anonymous = WebTestClient.Anonymous(factory);

        Task<HttpResponseMessage> PutAsync(Guid place, object body) => WebTestClient.SendJsonAsync(web, HttpMethod.Put, $"/api/places/{place}", body, ct);
        async Task MergeAsync(Guid place, Guid into) => Assert.Equal(
            HttpStatusCode.NoContent,
            (await WebTestClient.SendJsonAsync(web, HttpMethod.Post, $"/api/places/{place}/merge", new { intoPlaceId = into }, ct)).StatusCode);
        async Task<(decimal?, decimal?)> CoordinatesAsync(Guid place, HttpClient? reader = null) =>
            Coordinates(await WebTestClient.GetOkAsync(reader ?? web, $"/api/places/{place}", ct));

        Guid lyon = await WebTestClient.CreateAsync(web, "/api/places", new { name = "Lyon", latitude = 45.7640434m, longitude = 4.8356595m }, ct);
        Assert.Equal((45.764043m, 4.835660m), await CoordinatesAsync(lyon));

        // Half a pair, or one off the globe, is refused by a create and by a save, and changes nothing.
        foreach (object coordinates in new object[]
        {
            new { name = "Lyon", latitude = 45m },
            new { name = "Lyon", longitude = 4m },
            new { name = "Lyon", latitude = 90.0000001m, longitude = 4m },
            new { name = "Lyon", latitude = 45m, longitude = -181m },
        })
        {
            foreach (HttpResponseMessage refused in new[]
            {
                await WebTestClient.SendJsonAsync(web, HttpMethod.Post, "/api/places", coordinates, ct),
                await PutAsync(lyon, coordinates),
            })
            {
                Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
                Assert.Equal("invalid_value", (await refused.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString());
            }
        }

        Assert.Equal((45.764043m, 4.835660m), await CoordinatesAsync(lyon));

        // A save replaces the whole place, so one without coordinates clears them.
        Assert.Equal(HttpStatusCode.NoContent, (await PutAsync(lyon, new { name = "Lyon", latitude = -90m, longitude = 180m })).StatusCode);
        Assert.Equal((-90m, 180m), await CoordinatesAsync(lyon));
        Assert.Equal(HttpStatusCode.NoContent, (await PutAsync(lyon, new { name = "Lyon" })).StatusCode);
        Assert.Equal((null, null), await CoordinatesAsync(lyon));

        // A merge gives its coordinates to a place that has none, in the merge's own batch, and a place that has some keeps them.
        Guid lugdunum = await WebTestClient.CreateAsync(web, "/api/places", new { name = "Lugdunum", latitude = 45.76m, longitude = 4.82m }, ct);
        await MergeAsync(lugdunum, lyon);
        Assert.Equal((45.76m, 4.82m), await CoordinatesAsync(lyon));
        List<AuditEntry> entries = await TestAudit.EntriesAsync(factory, ct);
        AuditEntry removed = Assert.Single(entries, e => e.RecordId == lugdunum && e.OperationType != AuditOperationType.Create);
        AuditEntry copied = Assert.Single(entries, e => e.RecordId == lyon && e.BatchId == removed.BatchId);
        using JsonDocument after = JsonDocument.Parse(copied.After!);
        Assert.Equal(45.76m, after.RootElement.GetProperty("latitude").GetDecimal());

        Guid lion = await WebTestClient.CreateAsync(web, "/api/places", new { name = "Lion", latitude = 1m, longitude = 2m }, ct);
        await MergeAsync(lion, lyon);
        Assert.Equal((45.76m, 4.82m), await CoordinatesAsync(lyon));

        // Ana is living and Al is not. Her house is the only place in her street; he was buried in the town around both.
        Guid town = await WebTestClient.CreateAsync(web, "/api/places", new { name = "Town", latitude = 10m, longitude = 20m }, ct);
        Guid street = await WebTestClient.CreateAsync(web, "/api/places", new { name = "Street", parentPlaceId = town, latitude = 11m, longitude = 21m }, ct);
        Guid house = await WebTestClient.CreateAsync(web, "/api/places", new { name = "House", parentPlaceId = street, latitude = 12m, longitude = 22m }, ct);
        Guid region = await WebTestClient.CreateAsync(web, "/api/places", new { name = "Region", latitude = 13m, longitude = 23m }, ct);
        Assert.Equal(HttpStatusCode.NoContent, (await PutAsync(town, new { name = "Town", parentPlaceId = region, latitude = 10m, longitude = 20m })).StatusCode);
        Guid ana = await McpTestClient.CreatePersonAsync(client, "Ana", ct);
        Guid al = await McpTestClient.CreatePersonAsync(client, "Al", ct);
        foreach ((Guid person, Guid place, string type, string date) in new[] { (ana, house, "residence", "2020"), (al, town, "burial", "1950") })
        {
            await McpTestClient.CallOkAsync(
                client,
                "create_fact",
                $$$"""{"type": "{{{type}}}", "date": "{{{date}}}", "placeId": "{{{place}}}", "participants": [{"personId": "{{{person}}}", "role": "subject"}]}""",
                ct);
        }

        Assert.Equal(HttpStatusCode.NoContent, (await WebTestClient.SendJsonAsync(web, HttpMethod.Put, "/api/admin/access", new { publicAccess = true }, ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await PutLivingAsync(web, Audience("masked"), Audience("masked"), ct)).StatusCode);

        foreach (HttpClient reader in new[] { guestWeb, anonymous })
        {
            Assert.Equal((null, null), await CoordinatesAsync(house, reader));
            JsonElement masked = await WebTestClient.GetOkAsync(reader, $"/api/places/{street}", ct);
            Assert.Equal((null, null), Coordinates(masked));
            Assert.Equal((null, null), Coordinates(Assert.Single(masked.GetProperty("children").EnumerateArray())));

            // A place with a fact the reader sees shows its own, and so does one with such a fact somewhere inside it.
            JsonElement shown = await WebTestClient.GetOkAsync(reader, $"/api/places/{town}", ct);
            Assert.Equal((10m, 20m), Coordinates(shown));
            Assert.Equal((null, null), Coordinates(Assert.Single(shown.GetProperty("children").EnumerateArray())));
            JsonElement around = await WebTestClient.GetOkAsync(reader, $"/api/places/{region}", ct);
            Assert.Equal((13m, 23m), Coordinates(around));
            Assert.Equal((10m, 20m), Coordinates(Assert.Single(around.GetProperty("children").EnumerateArray())));
        }

        JsonElement full = await WebTestClient.GetOkAsync(web, $"/api/places/{street}", ct);
        Assert.Equal((11m, 21m), Coordinates(full));
        Assert.Equal((12m, 22m), Coordinates(Assert.Single(full.GetProperty("children").EnumerateArray())));
        Assert.Equal((12m, 22m), await CoordinatesAsync(house));
    }
}

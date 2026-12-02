using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;

using Kapwa.Core.Model;

using ModelContextProtocol.Client;

using Xunit;

namespace Kapwa.Tests;

public class RestBrowseEntriesTests(PostgresFixture postgres)
{
    [Fact]
    public async Task Both_entries_can_be_browsed_from_search_to_every_person_citation_and_image()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, User owner, _) = await TestTokens.MintAsync(factory, TokenScope.ReadWrite);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        Guid treeId = await McpTestClient.CreateTreeAsync(client, ct);
        LoadedEntry baptism = await TestEntries.LoadBaptismAsync(client, treeId, ct);
        LoadedEntry marriage = await TestEntries.LoadMarriageAsync(client, treeId, ct);

        JsonObject baptismFixture = await TestEntries.ReadBaptismFixtureAsync(ct);
        JsonObject marriageFixture = await TestEntries.ReadMarriageFixtureAsync(ct);
        Dictionary<Guid, string> names = [];
        foreach ((LoadedEntry entry, JsonObject fixture) in new[] { (baptism, baptismFixture), (marriage, marriageFixture) })
        {
            foreach (JsonNode? entryName in fixture["names"]!.AsArray())
            {
                if (entry.Persons.TryGetValue(entryName!["ref"]!.GetValue<string>(), out Guid linkedPerson))
                {
                    names[linkedPerson] = entryName["nameAsWritten"]!.GetValue<string>();
                }
            }
        }

        Dictionary<Guid, byte[]> images = [];
        foreach ((LoadedEntry entry, int padding) in new[] { (baptism, 16), (marriage, 17) })
        {
            byte[] png = TestMedia.Png(padding);
            await McpTestClient.CallOkAsync(
                client,
                "attach_media",
                JsonSerializer.Serialize(new { treeId, citationId = entry.CitationId, data = Convert.ToBase64String(png) }),
                ct);
            images[entry.CitationId] = png;
        }

        using HttpClient web = await WebTestClient.SignedInAsync(factory, owner.Id);
        HashSet<Guid> loadedPersons = [.. names.Keys];
        HashSet<Guid> citationsSeen = [];
        foreach ((Guid personId, string name) in names)
        {
            string firstWord = name.Split(' ', StringSplitOptions.RemoveEmptyEntries)[0];
            JsonElement found = await WebTestClient.GetOkAsync(web, $"/api/trees/{treeId}/search?q={Uri.EscapeDataString(firstWord)}&limit=50", ct);
            Assert.Contains(personId, found.GetProperty("results").EnumerateArray().Select(h => h.GetProperty("id").GetGuid()));

            JsonElement person = await WebTestClient.GetOkAsync(web, $"/api/trees/{treeId}/persons/{personId}", ct);
            foreach (JsonElement fact in person.GetProperty("facts").EnumerateArray())
            {
                AddCitations(fact.GetProperty("citations"), citationsSeen);
            }

            foreach (JsonElement relationship in person.GetProperty("relationships").EnumerateArray())
            {
                AddCitations(relationship.GetProperty("citations"), citationsSeen);
            }

            AddCitations(person.GetProperty("entries"), citationsSeen);
        }

        Assert.Equivalent(new[] { baptism.CitationId, marriage.CitationId }, citationsSeen.ToArray());

        foreach (Guid citationId in citationsSeen)
        {
            JsonElement citation = await WebTestClient.GetOkAsync(web, $"/api/trees/{treeId}/citations/{citationId}", ct);
            List<Guid> linked = [];
            foreach (JsonElement name in citation.GetProperty("names").EnumerateArray())
            {
                if (name.TryGetProperty("person", out JsonElement person) && person.ValueKind == JsonValueKind.Object)
                {
                    linked.Add(person.GetProperty("personId").GetGuid());
                }
            }

            foreach (JsonElement cited in citation.GetProperty("cites").EnumerateArray())
            {
                linked.AddRange(cited.GetProperty("persons").EnumerateArray().Select(p => p.GetProperty("personId").GetGuid()));
            }

            Assert.NotEmpty(linked);
            foreach (Guid personId in linked.Distinct())
            {
                Assert.Contains(personId, loadedPersons);
                await WebTestClient.GetOkAsync(web, $"/api/trees/{treeId}/persons/{personId}", ct);
            }

            JsonElement media = Assert.Single(citation.GetProperty("media").EnumerateArray());
            HttpResponseMessage served = await web.GetAsync($"/api/trees/{treeId}/media/{media.GetProperty("mediaId").GetGuid()}", ct);
            Assert.Equal(HttpStatusCode.OK, served.StatusCode);
            Assert.Equal(images[citationId], await served.Content.ReadAsByteArrayAsync(ct));
        }

        JsonElement childPedigree = await WebTestClient.GetOkAsync(web, $"/api/trees/{treeId}/persons/{baptism.Persons["child"]}/pedigree", ct);
        Assert.Equal(
            [(2, baptism.Persons["father"]), (3, baptism.Persons["mother"])],
            ParentSlots(childPedigree));

        JsonElement groomPedigree = await WebTestClient.GetOkAsync(web, $"/api/trees/{treeId}/persons/{marriage.Persons["groom"]}/pedigree", ct);
        Assert.Equal(
            [(2, marriage.Persons["groomFather"]), (3, marriage.Persons["groomMother"])],
            ParentSlots(groomPedigree));
    }

    [Fact]
    public async Task Both_entries_share_their_people_so_a_parent_is_one_relationship_citing_both_and_the_priest_has_both_entries()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        foreach (bool baptismFirst in new[] { true, false })
        {
            string connectionString = await postgres.CreateEmptyDatabaseAsync();
            await using KapwaApiFactory factory = new(connectionString);
            (string token, User owner, _) = await TestTokens.MintAsync(factory, TokenScope.ReadWrite);
            await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
            Guid treeId = await McpTestClient.CreateTreeAsync(client, ct);
            LoadedEntry baptism;
            LoadedEntry marriage;
            if (baptismFirst)
            {
                baptism = await TestEntries.LoadBaptismAsync(client, treeId, ct);
                marriage = await TestEntries.LoadMarriageAsync(client, treeId, ct);
            }
            else
            {
                marriage = await TestEntries.LoadMarriageAsync(client, treeId, ct);
                baptism = await TestEntries.LoadBaptismAsync(client, treeId, ct);
            }

            Guid[] distinct = baptism.Persons.Values.Concat(marriage.Persons.Values).Distinct().ToArray();
            Assert.Equal(8, distinct.Length);
            Assert.Equal(baptism.Persons["signer"], marriage.Persons["officiant"]);
            Assert.Equal(baptism.Persons["father"], marriage.Persons["groom"]);
            Assert.Equal(baptism.Persons["mother"], marriage.Persons["bride"]);

            using HttpClient web = await WebTestClient.SignedInAsync(factory, owner.Id);
            async Task<JsonElement> PersonAsync(Guid id) => await WebTestClient.GetOkAsync(web, $"/api/trees/{treeId}/persons/{id}", ct);

            foreach ((string parent, string child) in new[] { ("groomFather", "groom"), ("groomMother", "groom"), ("brideFather", "bride"), ("brideMother", "bride") })
            {
                JsonElement[] rows = (await PersonAsync(marriage.Persons[child])).GetProperty("relationships").EnumerateArray()
                    .Where(r => r.GetProperty("kind").GetString() == "parent_child" && r.GetProperty("otherPerson").GetProperty("personId").GetGuid() == marriage.Persons[parent])
                    .ToArray();
                JsonElement row = Assert.Single(rows);
                Assert.Equal("child", row.GetProperty("role").GetString());
                Assert.Equal(
                    new[] { baptism.CitationId, marriage.CitationId }.Order(),
                    row.GetProperty("citations").EnumerateArray().Select(c => c.GetProperty("citationId").GetGuid()).Order());
            }

            JsonElement priest = await PersonAsync(marriage.Persons["officiant"]);
            JsonElement[] entries = priest.GetProperty("entries").EnumerateArray().ToArray();
            Assert.Equal(
                new[] { baptism.CitationId, marriage.CitationId }.Order(),
                entries.Select(e => e.GetProperty("citationId").GetGuid()).Order());
            Assert.Equivalent(
                new[] { "Cura Párroco de Maribojoc", "Cura Párroco de este pueblo de Maribojoc" },
                entries.Select(e => e.GetProperty("untrusted").GetProperty("description").GetString()!).ToArray());

            JsonElement[] occupations = priest.GetProperty("facts").EnumerateArray()
                .Where(f => f.GetProperty("type").GetString() == "occupation").ToArray();
            Assert.Equal(2, occupations.Length);
            Assert.All(occupations, f => Assert.Equal("Cura Párroco", f.GetProperty("untrusted").GetProperty("value").GetString()));
            Assert.Equal(
                [("1914-11-17", marriage.CitationId), ("1917-10-14", baptism.CitationId)],
                occupations
                    .Select(f => (f.GetProperty("date").GetProperty("sortDate").GetString()!, Assert.Single(f.GetProperty("citations").EnumerateArray()).GetProperty("citationId").GetGuid()))
                    .Order()
                    .ToArray());
        }
    }

    [Fact]
    public async Task A_search_for_a_record_spelling_finds_the_person_the_entry_names()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, User owner, _) = await TestTokens.MintAsync(factory, TokenScope.ReadWrite);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        Guid treeId = await McpTestClient.CreateTreeAsync(client, ct);
        await TestEntries.LoadBaptismAsync(client, treeId, ct);
        LoadedEntry marriage = await TestEntries.LoadMarriageAsync(client, treeId, ct);

        using HttpClient web = await WebTestClient.SignedInAsync(factory, owner.Id);
        JsonElement found = await WebTestClient.GetOkAsync(web, $"/api/trees/{treeId}/search?q=molinsa", ct);

        JsonElement hit = Assert.Single(found.GetProperty("results").EnumerateArray());
        Assert.Equal(marriage.Persons["groomMother"], hit.GetProperty("id").GetGuid());
        Assert.Equal("Tomasa Molinsa", hit.GetProperty("untrusted").GetProperty("writtenAs").GetString());
    }

    [Fact]
    public async Task A_related_person_comes_with_their_sex()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, User owner, _) = await TestTokens.MintAsync(factory, TokenScope.ReadWrite);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        Guid treeId = await McpTestClient.CreateTreeAsync(client, ct);
        await TestEntries.LoadBaptismAsync(client, treeId, ct);
        LoadedEntry marriage = await TestEntries.LoadMarriageAsync(client, treeId, ct);

        using HttpClient web = await WebTestClient.SignedInAsync(factory, owner.Id);
        Guid groom = marriage.Persons["groom"];
        Guid father = marriage.Persons["groomFather"];
        Guid mother = marriage.Persons["groomMother"];

        JsonElement person = await WebTestClient.GetOkAsync(web, $"/api/trees/{treeId}/persons/{groom}", ct);
        Dictionary<Guid, string?> parents = person.GetProperty("relationships").EnumerateArray()
            .Where(r => r.GetProperty("kind").GetString() == "parent_child")
            .ToDictionary(
                r => r.GetProperty("otherPerson").GetProperty("personId").GetGuid(),
                r => r.GetProperty("otherPerson").GetProperty("sex").GetString());
        Assert.Equal("male", parents[father]);
        Assert.Equal("female", parents[mother]);

        JsonElement citation = await WebTestClient.GetOkAsync(web, $"/api/trees/{treeId}/citations/{marriage.CitationId}", ct);
        JsonElement[] pair = citation.GetProperty("cites").EnumerateArray()
            .Where(c => c.GetProperty("conclusionType").GetString() == "parent_child")
            .Select(c => c.GetProperty("persons").EnumerateArray().ToArray())
            .Single(p => p[0].GetProperty("personId").GetGuid() == father && p[1].GetProperty("personId").GetGuid() == groom);
        Assert.Equal(["male", "male"], pair.Select(p => p.GetProperty("sex").GetString()).ToArray());
    }

    private static void AddCitations(JsonElement items, HashSet<Guid> citations)
    {
        foreach (JsonElement item in items.EnumerateArray())
        {
            citations.Add(item.GetProperty("citationId").GetGuid());
        }
    }

    private static (int Number, Guid PersonId)[] ParentSlots(JsonElement pedigree) =>
        pedigree.GetProperty("slots").EnumerateArray()
            .Select(s => (s.GetProperty("number").GetInt32(), s.GetProperty("personId").GetGuid()))
            .Where(s => s.Item1 is 2 or 3)
            .ToArray();
}
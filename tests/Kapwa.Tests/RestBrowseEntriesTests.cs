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
            foreach (JsonNode? recordPerson in fixture["recordPersons"]!.AsArray())
            {
                names[entry.Persons[recordPerson!["ref"]!.GetValue<string>()]] = recordPerson["nameAsWritten"]!.GetValue<string>();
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
                AddCitations(fact.GetProperty("support"), citationsSeen);
            }

            foreach (JsonElement relationship in person.GetProperty("relationships").EnumerateArray())
            {
                AddCitations(relationship.GetProperty("support"), citationsSeen);
            }

            AddCitations(person.GetProperty("recordPersons"), citationsSeen);
        }

        Assert.Equivalent(new[] { baptism.CitationId, marriage.CitationId }, citationsSeen.ToArray());

        foreach (Guid citationId in citationsSeen)
        {
            JsonElement citation = await WebTestClient.GetOkAsync(web, $"/api/trees/{treeId}/citations/{citationId}", ct);
            List<Guid> linked = [];
            foreach (JsonElement recordPerson in citation.GetProperty("recordPersons").EnumerateArray())
            {
                linked.AddRange(recordPerson.GetProperty("links").EnumerateArray().Select(l => l.GetProperty("personId").GetGuid()));
            }

            foreach (JsonElement claim in citation.GetProperty("claims").EnumerateArray())
            {
                foreach (JsonElement support in claim.GetProperty("supports").EnumerateArray())
                {
                    linked.AddRange(support.GetProperty("persons").EnumerateArray().Select(p => p.GetProperty("personId").GetGuid()));
                }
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
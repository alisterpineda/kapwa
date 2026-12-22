using System.Text.Json;
using System.Text.Json.Nodes;

using Kapwa.Core.Model;

using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

using Xunit;

namespace Kapwa.Tests.Integration.Mcp;

public class BaptismCitationTests(PostgresFixture postgres)
{
    private static JsonElement[] Items(JsonElement array) => array.EnumerateArray().ToArray();

    [Fact]
    public async Task Loading_the_baptism_citation_gives_the_child_a_baptism_fact_of_his_own_and_puts_the_godfather_on_the_citation_s_list()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, User owner) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        TestDb testDb = new(connectionString);

        LoadedCitation loaded = await TestCitations.LoadBaptismAsync(client, ct);
        Assert.NotNull(loaded.BundleBatchId);
        IReadOnlyDictionary<string, Guid> persons = loaded.Persons;

        async Task<JsonElement> PersonAsync(string key) =>
            await McpTestClient.GetPersonAsync(client, persons[key], ct);

        JsonElement child = await PersonAsync("child");
        JsonElement[] facts = Items(child.GetProperty("facts"));
        Assert.Equal(["baptism", "birth"], facts.Select(f => f.GetProperty("type").GetString()!).Order().ToArray());

        JsonElement baptism = Assert.Single(facts, f => f.GetProperty("type").GetString() == "baptism");
        JsonElement participant = Assert.Single(Items(baptism.GetProperty("participants")));
        Assert.Equal(persons["child"], participant.GetProperty("personId").GetGuid());
        JsonElement baptismCitation = Assert.Single(Items(baptism.GetProperty("citations")));
        Assert.Equal(loaded.CitationId, baptismCitation.GetProperty("citationId").GetGuid());

        JsonElement[] relationships = Items(child.GetProperty("relationships"));
        Assert.Equal(2, relationships.Length);
        foreach (JsonElement relationship in relationships)
        {
            Assert.True(!relationship.TryGetProperty("status", out JsonElement status) || status.ValueKind == JsonValueKind.Null);
            Assert.Single(Items(relationship.GetProperty("citations")));
        }

        foreach (string parent in new[] { "father", "mother" })
        {
            JsonElement[] residences = Items((await PersonAsync(parent)).GetProperty("facts")).Where(f => f.GetProperty("type").GetString() == "residence").ToArray();
            JsonElement residence = Assert.Single(residences);
            Assert.False(residence.TryGetProperty("date", out JsonElement residenceDate) && residenceDate.ValueKind != JsonValueKind.Null);
            Assert.Equal("1917-10-14", (await McpTestClient.GetPersonAndCitationsAsync(client, persons[parent], ct)).Citations[loaded.CitationId].GetProperty("recordDate").GetProperty("sortDate").GetString());
            Assert.Equal("Jandig", residence.GetProperty("place").GetProperty("untrusted").GetProperty("name").GetString());
            Assert.Equal(loaded.CitationId, Assert.Single(Items(residence.GetProperty("citations"))).GetProperty("citationId").GetGuid());
        }

        using HttpClient web = await WebTestClient.SignedInAsync(factory, owner.Id);
        JsonElement citation = await WebTestClient.GetOkAsync(web, $"/api/citations/{loaded.CitationId}", ct);
        JsonElement[] names = Items(citation.GetProperty("names"));
        Assert.Equal(12, names.Length);
        JsonElement godfather = Assert.Single(names, n => n.GetProperty("untrusted").GetProperty("nameAsWritten").GetString() == "Vicente Pantillana");
        Assert.Equal("Godfather. \"padrino\"", godfather.GetProperty("untrusted").GetProperty("notes").GetString());
        Assert.False(godfather.TryGetProperty("person", out JsonElement godfatherPerson) && godfatherPerson.ValueKind == JsonValueKind.Object);
        Assert.Contains("396, struck through", citation.GetProperty("untrusted").GetProperty("notes").GetString());
        Assert.Contains("Diocese: Cebú", citation.GetProperty("source").GetProperty("untrusted").GetProperty("notes").GetString());

        long[] before = await testDb.CountRecordRowsAsync(ct, withAudit: true);
        string again = (await TestCitations.PrepareBaptismAsync(client, ct)).ToJsonString();
        CallToolResult refused = await McpTestClient.CallJsonAsync(client, "add_citation", again, ct);
        Assert.True(refused.IsError);
        Assert.StartsWith("citation_exists", McpTestClient.Text(refused));
        Assert.Equal(before, await testDb.CountRecordRowsAsync(ct, withAudit: true));
    }

    // The order the server's instructions give: one search, one read of the people found, one load.
    [Fact]
    public async Task The_baptism_is_loaded_in_three_calls_beside_the_marriage_that_shares_its_people()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        await TestCitations.LoadMarriageAsync(client, ct);
        JsonObject record = await TestCitations.ReadBaptismFixtureAsync(ct);
        JsonObject[] names = [.. record["names"]!.AsArray().Select(n => n!.AsObject())];
        const string place = "Tinago, Jandig, Maribojoc, Bohol, Philippines";

        JsonArray searches =
        [
            new JsonObject { ["kind"] = "place", ["query"] = place },
            new JsonObject { ["kind"] = "source", ["query"] = record["source"]!["title"]!.DeepClone() },
            new JsonObject { ["kind"] = "citation", ["url"] = record["citation"]!["repositories"]![0]!["url"]!.DeepClone() },
        ];
        foreach (JsonObject name in names)
        {
            JsonObject search = new() { ["kind"] = "person", ["query"] = name["nameAsWritten"]!.DeepClone() };
            if (name["person"]?["externalId"] is { } externalId)
            {
                search["externalId"] = externalId.DeepClone();
            }

            searches.Add(search);
        }

        // Call 1.
        JsonElement[] found = Items((await McpTestClient.CallOkAsync(client, "search", new JsonObject { ["searches"] = searches }.ToJsonString(), ct)).GetProperty("searches"));
        JsonElement at = Assert.Single(Items(found[0].GetProperty("results")));
        Assert.Equal(["Tinago"], at.GetProperty("untrusted").GetProperty("newNames").EnumerateArray().Select(n => n.GetString()));
        Assert.Empty(Items(found[1].GetProperty("results")));
        Assert.Empty(Items(found[2].GetProperty("results")));

        List<Guid> known = [];
        for (int index = 0; index < names.Length; index++)
        {
            if (Items(found[index + 3].GetProperty("results")) is [JsonElement hit])
            {
                known.Add(hit.GetProperty("id").GetGuid());
                names[index].Remove("person");
                names[index]["personId"] = known[^1].ToString();
            }
        }

        Assert.Equal(7, known.Count);

        // Call 2.
        JsonElement read = await McpTestClient.CallOkAsync(client, "get_people", JsonSerializer.Serialize(new { personIds = known }), ct);
        Assert.Equal(known, Items(read.GetProperty("people")).Select(p => p.GetProperty("id").GetGuid()));

        foreach (JsonNode? fact in record["facts"]!.AsArray())
        {
            if (fact!.AsObject().Remove("$place"))
            {
                fact["newPlace"] = new JsonObject
                {
                    ["names"] = JsonNode.Parse(at.GetProperty("untrusted").GetProperty("newNames").GetRawText()),
                    ["parentPlaceId"] = at.GetProperty("id").GetGuid().ToString(),
                };
            }
        }

        // Call 3.
        JsonElement loaded = await McpTestClient.CallOkAsync(client, "add_citation", record.ToJsonString(), ct);
        Assert.Equal(8, Items(loaded.GetProperty("names")).Count(n => n.TryGetProperty("personId", out _)));
        Assert.Equal(4, Items(loaded.GetProperty("relationships")).Count(r => !r.GetProperty("created").GetBoolean()));
        Assert.Single(Items(loaded.GetProperty("facts")).Where(f => f.TryGetProperty("newPlaceId", out _)).Select(f => f.GetProperty("newPlaceId").GetGuid()).Distinct());
    }
}

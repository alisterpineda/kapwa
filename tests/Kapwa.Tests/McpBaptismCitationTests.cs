using System.Text.Json;

using Kapwa.Core.Model;

using ModelContextProtocol.Client;

using Xunit;

namespace Kapwa.Tests;

public class McpBaptismCitationTests(PostgresFixture postgres)
{
    private static JsonElement[] Items(JsonElement array) => array.EnumerateArray().ToArray();

    [Fact]
    public async Task Loading_the_baptism_citation_gives_the_child_a_baptism_fact_of_his_own_and_puts_the_godfather_on_the_citation_s_list()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, User owner, _) = await TestTokens.MintAsync(factory, TokenScope.ReadWrite);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        TestDb testDb = new(connectionString);

        LoadedCitation loaded = await TestCitations.LoadBaptismAsync(client, ct);
        Assert.NotNull(loaded.BundleBatchId);
        IReadOnlyDictionary<string, Guid> persons = loaded.Persons;

        async Task<JsonElement> PersonAsync(string key) =>
            await McpTestClient.CallOkAsync(client, "get_person", $$$"""{"personId": "{{{persons[key]}}}"}""", ct);

        JsonElement child = await PersonAsync("child");
        JsonElement[] facts = Items(child.GetProperty("facts"));
        Assert.Equal(["baptism", "birth", "legitimacy"], facts.Select(f => f.GetProperty("type").GetString()!).Order().ToArray());

        JsonElement baptism = Assert.Single(facts, f => f.GetProperty("type").GetString() == "baptism");
        JsonElement participant = Assert.Single(Items(baptism.GetProperty("participants")));
        Assert.Equal(persons["child"], participant.GetProperty("personId").GetGuid());
        JsonElement baptismCitation = Assert.Single(Items(baptism.GetProperty("citations")));
        Assert.Equal(loaded.CitationId, baptismCitation.GetProperty("citationId").GetGuid());
        Assert.Equal("con mi licencia bautizó solemnemente", baptismCitation.GetProperty("untrusted").GetProperty("quote").GetString());

        JsonElement legitimacy = Assert.Single(facts, f => f.GetProperty("type").GetString() == "legitimacy");
        Assert.Equal("state", legitimacy.GetProperty("kind").GetString());
        Assert.False(legitimacy.TryGetProperty("date", out JsonElement legitimacyDate) && legitimacyDate.ValueKind != JsonValueKind.Null);
        Assert.Equal("1917-10-14", Assert.Single(Items(legitimacy.GetProperty("citations"))).GetProperty("recordDate").GetProperty("sortDate").GetString());

        JsonElement[] relationships = Items(child.GetProperty("relationships"));
        Assert.Equal(2, relationships.Length);
        foreach (JsonElement relationship in relationships)
        {
            Assert.Equal("proven", relationship.GetProperty("status").GetString());
            Assert.Single(Items(relationship.GetProperty("citations")));
        }

        foreach (string parent in new[] { "father", "mother" })
        {
            JsonElement[] residences = Items((await PersonAsync(parent)).GetProperty("facts")).Where(f => f.GetProperty("type").GetString() == "residence").ToArray();
            JsonElement residence = Assert.Single(residences);
            Assert.False(residence.TryGetProperty("date", out JsonElement residenceDate) && residenceDate.ValueKind != JsonValueKind.Null);
            Assert.Equal("1917-10-14", Assert.Single(Items(residence.GetProperty("citations"))).GetProperty("recordDate").GetProperty("sortDate").GetString());
            Assert.Equal("Jandig", residence.GetProperty("place").GetProperty("untrusted").GetProperty("name").GetString());
            Assert.Equal(loaded.CitationId, Assert.Single(Items(residence.GetProperty("citations"))).GetProperty("citationId").GetGuid());
        }

        using HttpClient web = await WebTestClient.SignedInAsync(factory, owner.Id);
        JsonElement citation = await WebTestClient.GetOkAsync(web, $"/api/citations/{loaded.CitationId}", ct);
        JsonElement[] names = Items(citation.GetProperty("names"));
        Assert.Equal(12, names.Length);
        JsonElement godfather = Assert.Single(names, n => n.GetProperty("untrusted").GetProperty("nameAsWritten").GetString() == "Vicente Pantillana");
        Assert.Equal("padrino", godfather.GetProperty("untrusted").GetProperty("description").GetString());
        Assert.False(godfather.TryGetProperty("person", out JsonElement godfatherPerson) && godfatherPerson.ValueKind == JsonValueKind.Object);
        Assert.Contains("396, struck through", citation.GetProperty("untrusted").GetProperty("notes").GetString());
        Assert.Contains("Diocese: Cebú", citation.GetProperty("source").GetProperty("untrusted").GetProperty("notes").GetString());

        long[] before = await testDb.CountRecordRowsAsync(ct, withAudit: true);
        LoadedCitation again = await TestCitations.LoadBaptismAsync(client, ct);
        Assert.Null(again.BundleBatchId);
        Assert.Equal(before, await testDb.CountRecordRowsAsync(ct, withAudit: true));
    }
}
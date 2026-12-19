using System.Text.Json;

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
            await McpTestClient.CallOkAsync(client, "get_person", $$$"""{"personId": "{{{persons[key]}}}"}""", ct);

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
            Assert.Equal("1917-10-14", Assert.Single(Items(residence.GetProperty("citations"))).GetProperty("recordDate").GetProperty("sortDate").GetString());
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
}
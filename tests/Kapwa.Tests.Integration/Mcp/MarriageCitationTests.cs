using System.Text.Json;

using Kapwa.Core.Model;

using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

using Xunit;

namespace Kapwa.Tests.Integration.Mcp;

public class MarriageCitationTests(PostgresFixture postgres)
{
    private static JsonElement[] Items(JsonElement array) => array.EnumerateArray().ToArray();

    [Fact]
    public async Task Loading_the_marriage_citation_cites_the_groom_s_birth_dates_his_states_and_a_second_load_is_refused()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, User owner) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        TestDb testDb = new(connectionString);

        LoadedCitation first = await TestCitations.LoadMarriageAsync(client, ct);
        Assert.NotNull(first.BundleBatchId);
        Assert.Equal(9, first.Names.Count);
        Assert.Equal(7, first.Persons.Count);
        Assert.DoesNotContain("witness1", first.Persons.Keys);
        Assert.DoesNotContain("witness2", first.Persons.Keys);

        async Task<JsonElement> GetPersonAsync(Guid personId) =>
            await McpTestClient.GetPersonAsync(client, personId, ct);

        JsonElement groom = await GetPersonAsync(first.Persons["groom"]);
        JsonElement bride = await GetPersonAsync(first.Persons["bride"]);
        JsonElement[] facts = Items(groom.GetProperty("facts"));
        Assert.Equal(["birth", "marriage", "residence"], facts.Select(f => f.GetProperty("type").GetString()!).Order().ToArray());

        JsonElement birth = Assert.Single(facts, f => f.GetProperty("type").GetString() == "birth");
        Assert.False(birth.GetProperty("unsourced").GetBoolean());
        Assert.Equal("abt 1891", birth.GetProperty("date").GetProperty("normalized").GetString());
        Assert.Equal("Maribojoc", birth.GetProperty("place").GetProperty("untrusted").GetProperty("name").GetString());
        Assert.Equal(first.CitationId, Assert.Single(Items(birth.GetProperty("citations"))).GetProperty("citationId").GetGuid());

        JsonElement residence = Assert.Single(facts, f => f.GetProperty("type").GetString() == "residence");
        Assert.False(residence.TryGetProperty("date", out JsonElement residenceDate) && residenceDate.ValueKind != JsonValueKind.Null);
        Assert.Equal("1914-11-17", (await McpTestClient.GetPersonAndCitationsAsync(client, residence.GetProperty("participants")[0].GetProperty("personId").GetGuid(), ct)).Citations[first.CitationId].GetProperty("recordDate").GetProperty("sortDate").GetString());

        JsonElement marriage = Assert.Single(facts, f => f.GetProperty("type").GetString() == "marriage");
        JsonElement[] participants = Items(marriage.GetProperty("participants"));
        Assert.Equal(2, participants.Length);
        Assert.All(participants, p => Assert.Equal("spouse", p.GetProperty("role").GetString()));
        Assert.Equal(
            new[] { first.Persons["groom"], first.Persons["bride"] }.Order(),
            participants.Select(p => p.GetProperty("personId").GetGuid()).Order());
        JsonElement brideMarriage = Assert.Single(Items(bride.GetProperty("facts")), f => f.GetProperty("type").GetString() == "marriage");
        Assert.Equal(marriage.GetProperty("id").GetGuid(), brideMarriage.GetProperty("id").GetGuid());

        JsonElement brideBirth = Assert.Single(Items(bride.GetProperty("facts")), f => f.GetProperty("type").GetString() == "birth");
        Assert.Equal("abt 1893", brideBirth.GetProperty("date").GetProperty("normalized").GetString());
        Assert.Equal("Maribojoc", brideBirth.GetProperty("place").GetProperty("untrusted").GetProperty("name").GetString());
        Assert.Single(Items(brideBirth.GetProperty("citations")));

        using HttpClient web = await WebTestClient.SignedInAsync(factory, owner.Id);
        JsonElement citation = await WebTestClient.GetOkAsync(web, $"/api/citations/{first.CitationId}", ct);
        foreach (string witness in new[] { "José Cabanura", "Josefa Molmisa" })
        {
            JsonElement name = Assert.Single(Items(citation.GetProperty("names")), n => n.GetProperty("untrusted").GetProperty("nameAsWritten").GetString() == witness);
            Assert.False(name.TryGetProperty("person", out JsonElement person) && person.ValueKind == JsonValueKind.Object);
            Assert.Contains("testigos de este matrimonio", name.GetProperty("untrusted").GetProperty("notes").GetString());
        }

        long[] before = await testDb.CountRecordRowsAsync(ct, withAudit: true);
        string again = (await TestCitations.PrepareMarriageAsync(client, ct)).ToJsonString();
        CallToolResult refused = await McpTestClient.CallJsonAsync(client, "add_citation", again, ct);
        Assert.True(refused.IsError);
        Assert.StartsWith("citation_exists", McpTestClient.Text(refused));
        Assert.Equal(before, await testDb.CountRecordRowsAsync(ct, withAudit: true));
    }
}
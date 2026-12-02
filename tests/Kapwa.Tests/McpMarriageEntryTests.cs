using System.Text.Json;

using Kapwa.Core.Model;

using ModelContextProtocol.Client;

using Xunit;

namespace Kapwa.Tests;

public class McpMarriageEntryTests(PostgresFixture postgres)
{
    private static JsonElement[] Items(JsonElement array) => array.EnumerateArray().ToArray();

    [Fact]
    public async Task Loading_the_marriage_entry_twice_cites_the_groom_s_birth_dates_his_states_and_adds_no_rows()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, User owner, _) = await TestTokens.MintAsync(factory, TokenScope.ReadWrite);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        Guid treeId = await McpTestClient.CreateTreeAsync(client, ct);
        TestDb testDb = new(connectionString);

        LoadedEntry first = await TestEntries.LoadMarriageAsync(client, treeId, ct);
        Assert.True(first.Bundle.GetProperty("created").GetBoolean());
        Assert.NotNull(first.BundleBatchId);
        Assert.Equal(9, first.Names.Count);
        Assert.Equal(7, first.Persons.Count);
        Assert.DoesNotContain("witness1", first.Persons.Keys);
        Assert.DoesNotContain("witness2", first.Persons.Keys);

        async Task<JsonElement> GetPersonAsync(Guid personId) =>
            await McpTestClient.CallOkAsync(client, "get_person", $$$"""{"treeId": "{{{treeId}}}", "personId": "{{{personId}}}"}""", ct);

        JsonElement groom = await GetPersonAsync(first.Persons["groom"]);
        JsonElement bride = await GetPersonAsync(first.Persons["bride"]);
        JsonElement[] facts = Items(groom.GetProperty("facts"));
        Assert.Equal(["birth", "marital_status", "marriage", "residence"], facts.Select(f => f.GetProperty("type").GetString()!).Order().ToArray());

        JsonElement birth = Assert.Single(facts, f => f.GetProperty("type").GetString() == "birth");
        Assert.False(birth.GetProperty("unsourced").GetBoolean());
        Assert.Equal("abt 1891", birth.GetProperty("date").GetProperty("normalized").GetString());
        Assert.Equal("Maribojoc", birth.GetProperty("place").GetProperty("untrusted").GetProperty("name").GetString());
        JsonElement[] birthCitations = Items(birth.GetProperty("citations"));
        Assert.Equal(2, birthCitations.Length);
        Assert.All(birthCitations, c => Assert.Equal(first.CitationId, c.GetProperty("citationId").GetGuid()));
        Assert.Equal(
            ["veintitres años de edad", "natural y vecino de este pueblo"],
            birthCitations.Select(c => c.GetProperty("untrusted").GetProperty("quote").GetString()!).ToArray());

        JsonElement groomStatus = Assert.Single(facts, f => f.GetProperty("type").GetString() == "marital_status");
        Assert.Equal("single", groomStatus.GetProperty("untrusted").GetProperty("value").GetString());
        Assert.Equal("1914-11-17", groomStatus.GetProperty("date").GetProperty("sortDate").GetString());
        Assert.Equal("soltero", Assert.Single(Items(groomStatus.GetProperty("citations"))).GetProperty("untrusted").GetProperty("quote").GetString());

        JsonElement brideStatus = Assert.Single(Items(bride.GetProperty("facts")), f => f.GetProperty("type").GetString() == "marital_status");
        Assert.Equal("single", brideStatus.GetProperty("untrusted").GetProperty("value").GetString());
        Assert.Equal("1914-11-17", brideStatus.GetProperty("date").GetProperty("sortDate").GetString());
        Assert.Equal("soltera", Assert.Single(Items(brideStatus.GetProperty("citations"))).GetProperty("untrusted").GetProperty("quote").GetString());

        JsonElement residence = Assert.Single(facts, f => f.GetProperty("type").GetString() == "residence");
        Assert.Equal("1914-11-17", residence.GetProperty("date").GetProperty("sortDate").GetString());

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
        Assert.Equal(2, Items(brideBirth.GetProperty("citations")).Length);

        using HttpClient web = await WebTestClient.SignedInAsync(factory, owner.Id);
        JsonElement citation = await WebTestClient.GetOkAsync(web, $"/api/trees/{treeId}/citations/{first.CitationId}", ct);
        foreach (string witness in new[] { "José Cabanura", "Josefa Molmisa" })
        {
            JsonElement name = Assert.Single(Items(citation.GetProperty("names")), n => n.GetProperty("untrusted").GetProperty("nameAsWritten").GetString() == witness);
            Assert.False(name.TryGetProperty("person", out JsonElement person) && person.ValueKind == JsonValueKind.Object);
            Assert.Contains("testigos de este matrimonio", name.GetProperty("untrusted").GetProperty("description").GetString());
        }

        long[] before = await testDb.CountRecordRowsAsync(ct, withAudit: true);
        LoadedEntry second = await TestEntries.LoadMarriageAsync(client, treeId, ct);
        Assert.False(second.Bundle.GetProperty("created").GetBoolean());
        Assert.Null(second.BundleBatchId);
        Assert.Equal(before, await testDb.CountRecordRowsAsync(ct, withAudit: true));
        Assert.Equal(first.Persons, second.Persons);
    }
}
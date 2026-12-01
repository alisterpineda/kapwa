using System.Text.Json;

using Kapwa.Core.Model;

using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

using Xunit;

namespace Kapwa.Tests;

public class McpPlaceTests(PostgresFixture postgres)
{
    [Fact]
    public async Task A_fact_points_at_a_place_and_keeps_the_place_as_written()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _, _) = await TestTokens.MintAsync(factory, TokenScope.ReadWrite);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        Guid treeId = await McpTestClient.CreateTreeAsync(client, ct);
        Guid otherTreeId = await McpTestClient.CreateTreeAsync(client, ct);

        async Task<Guid> CreatePlaceAsync(Guid tree, string name, Guid? parent = null)
        {
            string parentJson = parent is null ? "" : $$$""", "parentPlaceId": "{{{parent}}}" """;
            JsonElement created = await McpTestClient.CallOkAsync(
                client, "create_conclusion", $$$"""{"treeId": "{{{tree}}}", "kind": "place", "place": {"name": "{{{name}}}"{{{parentJson}}}}}""", ct);
            Assert.Equal("place", created.GetProperty("kind").GetString());
            return created.GetProperty("id").GetGuid();
        }

        Guid bohol = await CreatePlaceAsync(treeId, "Bohol");
        Guid maribojoc = await CreatePlaceAsync(treeId, "Maribojoc", bohol);
        Guid person = await McpTestClient.CreatePersonAsync(client, treeId, "Ana", ct);

        await McpTestClient.CallOkAsync(
            client,
            "create_conclusion",
            $$$"""
            {"treeId": "{{{treeId}}}", "kind": "fact", "fact": {"type": "residence", "placeId": "{{{maribojoc}}}", "placeAsWritten": "esta Iglesia de mi cargo",
              "participants": [{"personId": "{{{person}}}", "role": "subject", "principal": true}]}}
            """,
            ct);

        JsonElement bundle = await McpTestClient.CallOkAsync(
            client,
            "add_source_bundle",
            $$$"""
            {
              "treeId": "{{{treeId}}}",
              "source": {"title": "Register"},
              "citation": {"film": "F", "imageNumber": "1", "entryNumber": "1"},
              "recordPersons": [{"ref": "kid"}, {"ref": "dad"}],
              "claims": [
                {"type": "baptism", "placeAsWritten": "Maribojoc", "participants": [{"recordPerson": "kid", "role": "child", "principal": true}]},
                {"type": "parent_child", "participants": [{"recordPerson": "dad", "role": "parent"}, {"recordPerson": "kid", "role": "child"}]}
              ]
            }
            """,
            ct);
        JsonElement[] recordPersons = bundle.GetProperty("recordPersons").EnumerateArray().ToArray();
        Guid dad = await McpTestClient.CreatePersonAsync(client, treeId, "Luis", ct);
        await McpTestClient.LinkAsync(client, treeId, recordPersons[0].GetProperty("id").GetGuid(), person, ct);
        await McpTestClient.LinkAsync(client, treeId, recordPersons[1].GetProperty("id").GetGuid(), dad, ct);
        Guid baptismClaim = bundle.GetProperty("claimIds")[0].GetGuid();
        Guid parentChildClaim = bundle.GetProperty("claimIds")[1].GetGuid();

        JsonElement promoted = await McpTestClient.CallOkAsync(
            client, "promote_claim", $$$"""{"treeId": "{{{treeId}}}", "claimId": "{{{baptismClaim}}}", "placeId": "{{{bohol}}}"}""", ct);
        Guid baptismFact = promoted.GetProperty("conclusionId").GetGuid();

        JsonElement view = await McpTestClient.CallOkAsync(client, "get_person", $$$"""{"treeId": "{{{treeId}}}", "personId": "{{{person}}}"}""", ct);
        JsonElement[] facts = view.GetProperty("facts").EnumerateArray().ToArray();
        JsonElement residence = Assert.Single(facts, f => f.GetProperty("type").GetString() == "residence");
        JsonElement place = residence.GetProperty("place");
        Assert.Equal(maribojoc, place.GetProperty("id").GetGuid());
        Assert.Equal(bohol, place.GetProperty("parentPlaceId").GetGuid());
        Assert.Equal("Maribojoc", place.GetProperty("untrusted").GetProperty("name").GetString());
        Assert.Equal("esta Iglesia de mi cargo", residence.GetProperty("untrusted").GetProperty("placeAsWritten").GetString());

        JsonElement baptism = Assert.Single(facts, f => f.GetProperty("type").GetString() == "baptism");
        Assert.Equal(baptismFact, baptism.GetProperty("id").GetGuid());
        Assert.Equal(bohol, baptism.GetProperty("place").GetProperty("id").GetGuid());
        Assert.Equal("Maribojoc", baptism.GetProperty("untrusted").GetProperty("placeAsWritten").GetString());

        Guid foreignPlace = await CreatePlaceAsync(otherTreeId, "Cebu");
        TestDb testDb = new(connectionString);
        long places = await testDb.CountAsync("""SELECT count(*) FROM "Places" """, ct);
        long factCount = await testDb.CountAsync("""SELECT count(*) FROM "Facts" """, ct);

        Task AssertRefusedAsync(string tool, string json, string code) => McpTestClient.AssertRefusedAsync(client, tool, json, code, ct);

        await AssertRefusedAsync(
            "create_conclusion",
            $$$"""{"treeId": "{{{treeId}}}", "kind": "place", "place": {"name": "Tagbilaran", "parentPlaceId": "{{{foreignPlace}}}"}}""",
            "record_not_found");
        await AssertRefusedAsync("create_conclusion", $$$"""{"treeId": "{{{treeId}}}", "kind": "place", "place": {"name": "  "}}""", "invalid_text");
        await AssertRefusedAsync(
            "create_conclusion",
            $$$"""
            {"treeId": "{{{treeId}}}", "kind": "fact", "fact": {"type": "residence", "placeId": "{{{Guid.NewGuid()}}}",
              "participants": [{"personId": "{{{person}}}", "role": "subject", "principal": true}]}}
            """,
            "record_not_found");
        await AssertRefusedAsync(
            "promote_claim", $$$"""{"treeId": "{{{treeId}}}", "claimId": "{{{parentChildClaim}}}", "placeId": "{{{bohol}}}"}""", "invalid_argument");
        await AssertRefusedAsync(
            "promote_claim",
            $$$"""{"treeId": "{{{treeId}}}", "claimId": "{{{baptismClaim}}}", "targetId": "{{{baptismFact}}}", "placeId": "{{{bohol}}}"}""",
            "invalid_argument");

        Assert.Equal(places, await testDb.CountAsync("""SELECT count(*) FROM "Places" """, ct));
        Assert.Equal(factCount, await testDb.CountAsync("""SELECT count(*) FROM "Facts" """, ct));
        Assert.Equal(0, await testDb.CountAsync("""SELECT count(*) FROM "Relationships" """, ct));
    }
}
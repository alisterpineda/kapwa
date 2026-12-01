using System.Text.Json;

using Kapwa.Core.Model;

using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

using Xunit;

namespace Kapwa.Tests;

public class McpNameTests(PostgresFixture postgres)
{
    [Fact]
    public async Task A_person_name_keeps_its_parts_in_order_and_sorts_by_surnames_then_given_names()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _, _) = await TestTokens.MintAsync(factory, TokenScope.ReadWrite);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        Guid treeId = await McpTestClient.CreateTreeAsync(client, ct);

        JsonElement created = await McpTestClient.CallOkAsync(
            client,
            "create_conclusion",
            $$$"""
            {"treeId": "{{{treeId}}}", "kind": "person", "person": {"nameAsWritten": "Dña. María de la Peña y Ávila", "nameParts": [
              {"type": "title", "value": "Dña."},
              {"type": "given", "value": "María"},
              {"type": "surname_prefix", "value": "de la"},
              {"type": "paternal_surname", "value": "Peña"},
              {"type": "maternal_surname", "value": "Ávila"}]}}
            """,
            ct);
        Guid personId = created.GetProperty("id").GetGuid();
        Guid batchId = created.GetProperty("batchId").GetGuid();

        JsonElement view = await McpTestClient.CallOkAsync(client, "get_person", $$$"""{"treeId": "{{{treeId}}}", "personId": "{{{personId}}}"}""", ct);
        JsonElement name = Assert.Single(view.GetProperty("names").EnumerateArray());
        Assert.Equal("de la pena avila, maria", name.GetProperty("sortKey").GetString());
        JsonElement[] parts = name.GetProperty("parts").EnumerateArray().ToArray();
        Assert.Equal(
            ["title", "given", "surname_prefix", "paternal_surname", "maternal_surname"],
            parts.Select(p => p.GetProperty("type").GetString()));
        Assert.Equal(
            ["Dña.", "María", "de la", "Peña", "Ávila"],
            parts.Select(p => p.GetProperty("untrusted").GetProperty("value").GetString()));

        Guid plainId = await McpTestClient.CreatePersonAsync(client, treeId, "José Cabanura", ct);
        JsonElement plain = await McpTestClient.CallOkAsync(client, "get_person", $$$"""{"treeId": "{{{treeId}}}", "personId": "{{{plainId}}}"}""", ct);
        JsonElement plainName = Assert.Single(plain.GetProperty("names").EnumerateArray());
        Assert.Equal("jose cabanura", plainName.GetProperty("sortKey").GetString());
        Assert.Empty(plainName.GetProperty("parts").EnumerateArray());

        async Task<string?> SortKeyOfAsync(string partsJson)
        {
            JsonElement made = await McpTestClient.CallOkAsync(
                client,
                "create_conclusion",
                $$$"""{"treeId": "{{{treeId}}}", "kind": "person", "person": {"nameAsWritten": "X", "nameParts": [{{{partsJson}}}]}}""",
                ct);
            JsonElement got = await McpTestClient.CallOkAsync(
                client, "get_person", $$$"""{"treeId": "{{{treeId}}}", "personId": "{{{made.GetProperty("id").GetGuid()}}}"}""", ct);
            return Assert.Single(got.GetProperty("names").EnumerateArray()).GetProperty("sortKey").GetString();
        }

        // A name with only given parts, or only surnames, has no comma to sort it ahead of every other name.
        Assert.Equal("maria luisa", await SortKeyOfAsync("""{"type": "given", "value": "María"}, {"type": "middle", "value": "Luisa"}"""));
        Assert.Equal("pena", await SortKeyOfAsync("""{"type": "paternal_surname", "value": "Peña"}"""));

        TestDb testDb = new(connectionString);
        Assert.Equal(5, await testDb.CountAsync($"""SELECT count(*) FROM "AuditEntries" WHERE "BatchId" = '{batchId}' AND "RecordType" = 'name_part' """, ct));
        long persons = await testDb.CountAsync("""SELECT count(*) FROM "Persons" """, ct);
        long nameParts = await testDb.CountAsync("""SELECT count(*) FROM "NameParts" """, ct);

        Task AssertRefusedAsync(string partJson, string code) =>
            McpTestClient.AssertRefusedAsync(
                client,
                "create_conclusion",
                $$$"""{"treeId": "{{{treeId}}}", "kind": "person", "person": {"nameAsWritten": "X", "nameParts": [{{{partJson}}}]}}""",
                code,
                ct);

        await AssertRefusedAsync("""{"type": "first", "value": "Ana"}""", "invalid_value");
        await AssertRefusedAsync("""{"type": "given", "value": "  "}""", "invalid_text");
        await AssertRefusedAsync("null", "invalid_value");

        Assert.Equal(persons, await testDb.CountAsync("""SELECT count(*) FROM "Persons" """, ct));
        Assert.Equal(nameParts, await testDb.CountAsync("""SELECT count(*) FROM "NameParts" """, ct));
    }
}
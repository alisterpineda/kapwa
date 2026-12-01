using System.Text.Json;

using Kapwa.Core.Model;

using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

using Xunit;

namespace Kapwa.Tests;

public class McpExternalIdTests(PostgresFixture postgres)
{
    [Fact]
    public async Task Find_or_create_person_creates_once_and_then_finds_by_external_id()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, User user, _) = await TestTokens.MintAsync(factory, TokenScope.ReadWrite);
        (string readToken, _, _) = await TestTokens.MintAsync(factory, TokenScope.ReadOnly, userName: user.UserName);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        await using McpClient reader = await McpTestClient.ConnectAsync(factory, readToken);
        TestDb testDb = new(connectionString);
        Guid treeId = await McpTestClient.CreateTreeAsync(client, ct);
        Guid otherTreeId = await McpTestClient.CreateTreeAsync(client, ct);

        static string Call(Guid tree, string value, string name, string system = "familysearch", string? key = null) =>
            $$$"""
            {"treeId": "{{{tree}}}", "externalId": {"system": "{{{system}}}", "value": "{{{value}}}"}, "person": {"nameAsWritten": "{{{name}}}"}{{{(key is null ? "" : $$$""", "idempotencyKey": "{{{key}}}" """)}}}}
            """;

        JsonElement created = await McpTestClient.CallOkAsync(client, "find_or_create_person", Call(treeId, "PJJW-YBJ", "Antonio Alagon"), ct);
        Assert.True(created.GetProperty("created").GetBoolean());
        Guid batchId = created.GetProperty("batchId").GetGuid();
        Guid personId = created.GetProperty("personId").GetGuid();
        foreach (string recordType in new[] { "person", "person_name", "external_id" })
        {
            Assert.Equal(1, await testDb.CountAsync($"""SELECT count(*) FROM "AuditEntries" WHERE "BatchId" = '{batchId}' AND "RecordType" = '{recordType}' """, ct));
        }

        long audits = await testDb.CountAsync("""SELECT count(*) FROM "AuditEntries" """, ct);
        JsonElement found = await McpTestClient.CallOkAsync(client, "find_or_create_person", Call(treeId, "PJJW-YBJ", "Someone Else"), ct);
        Assert.False(found.GetProperty("created").GetBoolean());
        Assert.True(!found.TryGetProperty("batchId", out JsonElement foundBatch) || foundBatch.ValueKind == JsonValueKind.Null);
        Assert.Equal(personId, found.GetProperty("personId").GetGuid());
        Assert.Equal(1, await testDb.CountAsync("""SELECT count(*) FROM "Persons" WHERE "TreeId" = @tree""", ct, ("tree", treeId)));
        Assert.Equal(audits, await testDb.CountAsync("""SELECT count(*) FROM "AuditEntries" """, ct));

        JsonElement view = await McpTestClient.CallOkAsync(client, "get_person", $$$"""{"treeId": "{{{treeId}}}", "personId": "{{{personId}}}"}""", ct);
        Assert.Equal("Antonio Alagon", Assert.Single(view.GetProperty("names").EnumerateArray()).GetProperty("untrusted").GetProperty("nameAsWritten").GetString());
        JsonElement externalId = Assert.Single(view.GetProperty("externalIds").EnumerateArray());
        Assert.Equal("familysearch", externalId.GetProperty("system").GetString());
        Assert.Equal("PJJW-YBJ", externalId.GetProperty("untrusted").GetProperty("value").GetString());
        Assert.False(externalId.TryGetProperty("value", out _));

        JsonElement elsewhere = await McpTestClient.CallOkAsync(client, "find_or_create_person", Call(otherTreeId, "PJJW-YBJ", "Antonio Alagon"), ct);
        Assert.True(elsewhere.GetProperty("created").GetBoolean());
        Assert.NotEqual(personId, elsewhere.GetProperty("personId").GetGuid());

        JsonElement keyed = await McpTestClient.CallOkAsync(client, "find_or_create_person", Call(treeId, "PJJW-BX7", "Aleja Ramasola", key: "k1"), ct);
        JsonElement replayed = await McpTestClient.CallOkAsync(client, "find_or_create_person", Call(treeId, "PJJW-BX7", "Aleja Ramasola", key: "k1"), ct);
        Assert.True(keyed.GetProperty("created").GetBoolean());
        Assert.True(replayed.GetProperty("created").GetBoolean());
        Assert.Equal(keyed.GetProperty("batchId").GetGuid(), replayed.GetProperty("batchId").GetGuid());
        Assert.Equal(keyed.GetProperty("personId").GetGuid(), replayed.GetProperty("personId").GetGuid());
        Assert.Equal(1, await testDb.CountAsync("""SELECT count(*) FROM "ExternalIds" WHERE "Value" = 'PJJW-BX7' """, ct));
        await McpTestClient.AssertRefusedAsync(client, "find_or_create_person", Call(treeId, "PJJW-BX7", "Another Name", key: "k1"), "idempotency_conflict", ct);

        long externalIds = await testDb.CountAsync("""SELECT count(*) FROM "ExternalIds" """, ct);
        long persons = await testDb.CountAsync("""SELECT count(*) FROM "Persons" """, ct);
        await McpTestClient.AssertRefusedAsync(client, "find_or_create_person", Call(treeId, "PJJW-NEW", "Ana", system: "ancestry"), "invalid_value", ct);
        await McpTestClient.AssertRefusedAsync(client, "find_or_create_person", Call(treeId, "  ", "Ana"), "invalid_text", ct);
        await McpTestClient.AssertRefusedAsync(reader, "find_or_create_person", Call(treeId, "PJJW-YBJ", "Antonio Alagon"), "forbidden_scope", ct);
        await McpTestClient.AssertRefusedAsync(reader, "find_or_create_person", Call(treeId, "PJJW-NEW", "Ana"), "forbidden_scope", ct);
        Assert.Equal(externalIds, await testDb.CountAsync("""SELECT count(*) FROM "ExternalIds" """, ct));
        Assert.Equal(persons, await testDb.CountAsync("""SELECT count(*) FROM "Persons" """, ct));
    }
}
using System.Text.Json;

using Kapwa.Core.Model;

using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

using Xunit;

namespace Kapwa.Tests;

public class McpPersonExternalIdTests(PostgresFixture postgres)
{
    [Fact]
    public async Task A_person_created_with_an_external_ID_is_found_by_it_and_cannot_be_created_twice()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        TestDb testDb = new(connectionString);

        static string Create(string value, string name, string system = "familysearch") =>
            $$$"""
            {"nameAsWritten": "{{{name}}}", "externalId": {"system": "{{{system}}}", "value": "{{{value}}}"}}
            """;

        Assert.Null(await McpTestClient.FindPersonByExternalIdAsync(client, "PJJW-YBJ", ct));

        JsonElement created = await McpTestClient.CallOkAsync(client, "create_person", Create("PJJW-YBJ", "Antonio Alagon"), ct);
        Guid batchId = created.GetProperty("batchId").GetGuid();
        Guid personId = created.GetProperty("personId").GetGuid();
        foreach (string recordType in new[] { "person", "person_name", "external_id" })
        {
            Assert.Equal(1, await testDb.CountAsync($"""SELECT count(*) FROM "AuditEntries" WHERE "BatchId" = '{batchId}' AND "RecordType" = '{recordType}' """, ct));
        }

        Assert.Equal(personId, await McpTestClient.FindPersonByExternalIdAsync(client, "PJJW-YBJ", ct));
        JsonElement hit = Assert.Single((await McpTestClient.CallOkAsync(
            client, "search", """{"kind": "person", "externalId": {"system": "familysearch", "value": "PJJW-YBJ"}}""", ct))
            .GetProperty("results").EnumerateArray());
        Assert.Equal("Antonio Alagon", hit.GetProperty("untrusted").GetProperty("nameAsWritten").GetString());

        JsonElement view = await McpTestClient.CallOkAsync(client, "get_person", $$$"""{"personId": "{{{personId}}}"}""", ct);
        Assert.Equal("Antonio Alagon", Assert.Single(view.GetProperty("names").EnumerateArray()).GetProperty("untrusted").GetProperty("nameAsWritten").GetString());
        JsonElement externalId = Assert.Single(view.GetProperty("externalIds").EnumerateArray());
        Assert.Equal("familysearch", externalId.GetProperty("system").GetString());
        Assert.Equal("PJJW-YBJ", externalId.GetProperty("untrusted").GetProperty("value").GetString());
        Assert.False(externalId.TryGetProperty("value", out _));

        long[] counts = await testDb.CountRecordRowsAsync(ct, withAudit: true);
        await McpTestClient.AssertRefusedAsync(client, "create_person", Create("PJJW-YBJ", "Someone Else"), "external_id_exists", ct);
        await McpTestClient.AssertRefusedAsync(client, "create_person", Create("PJJW-NEW", "Ana", system: "ancestry"), "invalid_value", ct);
        await McpTestClient.AssertRefusedAsync(client, "create_person", Create("  ", "Ana"), "invalid_text", ct);
        Assert.Equal(counts, await testDb.CountRecordRowsAsync(ct, withAudit: true));

        await McpTestClient.AssertRefusedAsync(
            client, "search", """{"kind": "person", "externalId": {"system": "ancestry", "value": "PJJW-YBJ"}}""", "invalid_value", ct);
        await McpTestClient.AssertRefusedAsync(
            client, "search", """{"kind": "person", "externalId": {"system": "familysearch", "value": " "}}""", "invalid_text", ct);
        await McpTestClient.AssertRefusedAsync(
            client, "search", """{"kind": "place", "externalId": {"system": "familysearch", "value": "PJJW-YBJ"}}""", "invalid_value", ct);
        await McpTestClient.AssertRefusedAsync(
            client, "search", """{"kind": "person", "query": "Antonio", "externalId": {"system": "familysearch", "value": "PJJW-YBJ"}}""", "invalid_value", ct);
    }
}

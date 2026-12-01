using System.Text.Json;

using Kapwa.Core.Model;

using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

using Npgsql;

using Xunit;

namespace Kapwa.Tests;

public class McpWriteToolTests(PostgresFixture postgres)
{
    [Fact]
    public async Task Every_write_tool_replays_by_idempotency_key_refuses_a_read_only_token_and_audits_one_batch()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string writeToken, User user, AccessToken writeRow) = await TestTokens.MintAsync(factory, TokenScope.ReadWrite, "writer");
        (string readToken, _, _) = await TestTokens.MintAsync(factory, TokenScope.ReadOnly, userName: user.UserName);
        await using McpClient writer = await McpTestClient.ConnectAsync(factory, writeToken);
        await using McpClient reader = await McpTestClient.ConnectAsync(factory, readToken);
        TestDb testDb = new(connectionString);
        Guid treeId = await McpTestClient.CreateTreeAsync(writer, ct);

        Guid personId = default;
        Guid recordPersonId = default;
        Guid claimId = default;
        Guid citationId = default;
        string pngData = Convert.ToBase64String([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, .. new byte[16]]);
        string jpegData = Convert.ToBase64String([0xFF, 0xD8, 0xFF, .. new byte[16]]);

        (string Tool, Func<string, string> Original, Func<string, string> Conflicting)[] calls =
        [
            (
                "add_source_bundle",
                key => BundleJson(treeId, "Register A", key),
                key => BundleJson(treeId, "Register B", key)
            ),
            (
                "create_conclusion",
                key => $$$"""{"treeId": "{{{treeId}}}", "kind": "person", "person": {"nameAsWritten": "Ana"}, "idempotencyKey": "{{{key}}}"}""",
                key => $$$"""{"treeId": "{{{treeId}}}", "kind": "person", "person": {"nameAsWritten": "Anna"}, "idempotencyKey": "{{{key}}}"}"""
            ),
            (
                "link_record_persons",
                key => LinkJson(treeId, recordPersonId, personId, "because", key),
                key => LinkJson(treeId, recordPersonId, personId, "otherwise", key)
            ),
            (
                "promote_claim",
                key => $$$"""{"treeId": "{{{treeId}}}", "claimId": "{{{claimId}}}", "note": "first", "idempotencyKey": "{{{key}}}"}""",
                key => $$$"""{"treeId": "{{{treeId}}}", "claimId": "{{{claimId}}}", "note": "second", "idempotencyKey": "{{{key}}}"}"""
            ),
            (
                "find_or_create_person",
                key => $$$"""{"treeId": "{{{treeId}}}", "externalId": {"system": "familysearch", "value": "PJJW-YBJ"}, "person": {"nameAsWritten": "Ana"}, "idempotencyKey": "{{{key}}}"}""",
                key => $$$"""{"treeId": "{{{treeId}}}", "externalId": {"system": "familysearch", "value": "PJJW-YBJ"}, "person": {"nameAsWritten": "Anna"}, "idempotencyKey": "{{{key}}}"}"""
            ),
            (
                "attach_media",
                key => $$$"""{"treeId": "{{{treeId}}}", "citationId": "{{{citationId}}}", "data": "{{{pngData}}}", "idempotencyKey": "{{{key}}}"}""",
                key => $$$"""{"treeId": "{{{treeId}}}", "citationId": "{{{citationId}}}", "data": "{{{jpegData}}}", "idempotencyKey": "{{{key}}}"}"""
            ),
        ];

        List<Guid> batchIds = [];
        for (int i = 0; i < calls.Length; i++)
        {
            (string tool, Func<string, string> original, Func<string, string> conflicting) = calls[i];
            string key = $"key-{tool}-{Guid.NewGuid()}";
            long[] before = await testDb.CountRecordRowsAsync(ct);

            CallToolResult refused = await McpTestClient.CallJsonAsync(reader, tool, original(key), ct);
            Assert.True(refused.IsError);
            Assert.StartsWith("forbidden_scope", McpTestClient.Text(refused));
            Assert.Equal(before, await testDb.CountRecordRowsAsync(ct));

            CallToolResult first = await McpTestClient.CallJsonAsync(writer, tool, original(key), ct);
            Assert.NotEqual(true, first.IsError);
            JsonElement structured = first.StructuredContent!.Value;
            long[] after = await testDb.CountRecordRowsAsync(ct);
            long added = after.Sum() - before.Sum();
            Assert.True(added > 0);

            CallToolResult replay = await McpTestClient.CallJsonAsync(writer, tool, original(key), ct);
            Assert.NotEqual(true, replay.IsError);
            Assert.Equal(structured.GetRawText(), replay.StructuredContent!.Value.GetRawText());
            Assert.Equal(McpTestClient.Text(first), McpTestClient.Text(replay));
            Assert.Equal(after, await testDb.CountRecordRowsAsync(ct));

            CallToolResult conflict = await McpTestClient.CallJsonAsync(writer, tool, conflicting(key), ct);
            Assert.True(conflict.IsError);
            Assert.StartsWith("idempotency_conflict", McpTestClient.Text(conflict));
            Assert.Equal(after, await testDb.CountRecordRowsAsync(ct));

            Guid batchId = structured.GetProperty("batchId").GetGuid();
            batchIds.Add(batchId);
            await using NpgsqlConnection connection = new(connectionString);
            await connection.OpenAsync(ct);
            await using NpgsqlCommand command = new(
                """SELECT "VersionAfter", "ClientId", "ClientName" FROM "AuditEntries" WHERE "BatchId" = @batch""", connection);
            command.Parameters.AddWithValue("batch", batchId);
            await using NpgsqlDataReader rows = await command.ExecuteReaderAsync(ct);
            long audited = 0;
            while (await rows.ReadAsync(ct))
            {
                Assert.Equal(1, rows.GetInt32(0));
                Assert.Equal(writeRow.Id, rows.GetGuid(1));
                Assert.Equal("writer", rows.GetString(2));
                audited++;
            }

            Assert.Equal(added, audited);

            switch (i)
            {
                case 0:
                    recordPersonId = structured.GetProperty("recordPersons")[0].GetProperty("id").GetGuid();
                    claimId = structured.GetProperty("claimIds")[0].GetGuid();
                    citationId = structured.GetProperty("citationId").GetGuid();
                    break;
                case 1:
                    personId = structured.GetProperty("id").GetGuid();
                    break;
            }
        }

        Assert.Equal(6, batchIds.Distinct().Count());

        foreach ((string tool, string json) in new[]
        {
            ("add_source_bundle", BundleJson(treeId, "Register C", "k", bothSourceAndId: true)),
            ("create_conclusion", $$$"""{"treeId": "{{{treeId}}}", "kind": "couple"}"""),
            ("promote_claim", $$$"""{"treeId": "{{{treeId}}}", "claimId": "{{{Guid.NewGuid()}}}"}"""),
            ("find_or_create_person", $$$"""{"treeId": "{{{treeId}}}", "externalId": {"system": "familysearch", "value": "X"}, "person": {"nameAsWritten": "Ana"}}"""),
            ("attach_media", $$$"""{"treeId": "{{{treeId}}}", "citationId": "{{{citationId}}}", "data": "{{{pngData}}}"}"""),
        })
        {
            CallToolResult refused = await McpTestClient.CallJsonAsync(reader, tool, json, ct);
            Assert.True(refused.IsError);
            Assert.StartsWith("forbidden_scope", McpTestClient.Text(refused));
        }

        CallToolResult read = await McpTestClient.CallJsonAsync(
            reader, "get_person", $$$"""{"treeId": "{{{treeId}}}", "personId": "{{{personId}}}"}""", ct);
        Assert.NotEqual(true, read.IsError);
    }

    private static string BundleJson(Guid treeId, string title, string key, bool bothSourceAndId = false) =>
        $$$"""
        {
          "treeId": "{{{treeId}}}",
          "source": {"title": "{{{title}}}"},
          {{{(bothSourceAndId ? $"\"sourceId\": \"{Guid.NewGuid()}\"," : string.Empty)}}}
          "citation": {"film": "F", "imageNumber": "1", "entryNumber": "1"},
          "recordPersons": [{"ref": "kid"}],
          "claims": [{"type": "birth", "participants": [{"recordPerson": "kid", "role": "child", "principal": true}]}],
          "idempotencyKey": "{{{key}}}"
        }
        """;

    private static string LinkJson(Guid treeId, Guid recordPersonId, Guid personId, string reasoning, string key) =>
        $$$"""
        {
          "treeId": "{{{treeId}}}",
          "links": [{"recordPersonId": "{{{recordPersonId}}}", "personId": "{{{personId}}}", "confidence": "high", "reasoning": "{{{reasoning}}}"}],
          "idempotencyKey": "{{{key}}}"
        }
        """;
}
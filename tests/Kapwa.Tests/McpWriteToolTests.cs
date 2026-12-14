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
    public async Task Write_tools_take_no_idempotency_key()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _) = await TestTokens.MintAsync(factory, "writer");
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);

        IList<McpClientTool> tools = await client.ListToolsAsync(cancellationToken: ct);

        foreach (string name in new[] { "add_citation", "create_conclusion", "delete_conclusion", "update_conclusion", "update_citation", "find_or_create_person", "attach_media" })
        {
            McpClientTool tool = Assert.Single(tools, t => t.Name == name);
            Assert.False(tool.ProtocolTool.InputSchema.GetProperty("properties").TryGetProperty("idempotencyKey", out _), name);
        }
    }

    [Fact]
    public async Task Every_write_tool_audits_one_batch()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string writeToken, _) = await TestTokens.MintAsync(factory, "writer");
        await using McpClient writer = await McpTestClient.ConnectAsync(factory, writeToken);
        TestDb testDb = new(connectionString);

        Guid citationId = default;
        string pngData = Convert.ToBase64String([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, .. new byte[16]]);

        (string Tool, Func<string> Call)[] calls =
        [
            ("add_citation", () => BundleJson("Register A")),
            ("create_conclusion", () => """{"kind": "person", "person": {"nameAsWritten": "Ana"}}"""),
            ("find_or_create_person", () => """{"externalId": {"system": "familysearch", "value": "PJJW-YBJ"}, "person": {"nameAsWritten": "Ana"}}"""),
            ("attach_media", () => $$$"""{"citationId": "{{{citationId}}}", "data": "{{{pngData}}}"}"""),
        ];

        List<Guid> batchIds = [];
        for (int i = 0; i < calls.Length; i++)
        {
            (string tool, Func<string> call) = calls[i];
            long[] before = await testDb.CountRecordRowsAsync(ct);

            CallToolResult first = await McpTestClient.CallJsonAsync(writer, tool, call(), ct);
            Assert.NotEqual(true, first.IsError);
            JsonElement structured = first.StructuredContent!.Value;
            long[] after = await testDb.CountRecordRowsAsync(ct);
            long added = after.Sum() - before.Sum();
            Assert.True(added > 0);

            Guid batchId = structured.GetProperty("batchId").GetGuid();
            batchIds.Add(batchId);
            await using NpgsqlConnection connection = new(connectionString);
            await connection.OpenAsync(ct);
            await using NpgsqlCommand command = new(
                """SELECT "VersionAfter", "ClientId" FROM "AuditEntries" WHERE "BatchId" = @batch""", connection);
            command.Parameters.AddWithValue("batch", batchId);
            await using NpgsqlDataReader rows = await command.ExecuteReaderAsync(ct);
            long audited = 0;
            while (await rows.ReadAsync(ct))
            {
                Assert.Equal(1, rows.GetInt32(0));
                Assert.Equal("writer", rows.GetString(1));
                audited++;
            }

            Assert.Equal(added, audited);

            if (i == 0)
            {
                citationId = structured.GetProperty("citationId").GetGuid();
            }
        }

        Assert.Equal(4, batchIds.Distinct().Count());
    }

    private static string BundleJson(string title, bool bothSourceAndId = false) =>
        $$$"""
        {
          "source": {"title": "{{{title}}}"},
          {{{(bothSourceAndId ? $"\"sourceId\": \"{Guid.NewGuid()}\"," : string.Empty)}}}
          "citation": {"locator": "no. 1", "repositories": [{"repositoryName": "Register Archive"}]},
          "names": [{"ref": "kid", "nameAsWritten": "Ana", "person": {"nameAsWritten": "Ana"}}],
          "facts": [{"type": "birth", "participants": [{"name": "kid", "role": "child"}]}]
        }
        """;
}
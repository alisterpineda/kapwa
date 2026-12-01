using Kapwa.Core.Model;

using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

using Xunit;

namespace Kapwa.Tests;

public class McpTemplateTests(PostgresFixture postgres)
{
    private static string Bundle(Guid treeId, string entryNumber, string? source = "\"templateKey\": \"parish_register\", \"fields\": {\"parish\": \"Maribojoc\"}", string? citation = "\"templateKey\": \"baptism_entry\", \"fields\": {\"feeCura\": \"P 0.30\"}") =>
        $$$"""
        {
          "treeId": "{{{treeId}}}",
          "source": {"title": "Register A"{{{(source is null ? "" : ", " + source)}}}},
          "citation": {"film": "F", "imageNumber": "1", "entryNumber": "{{{entryNumber}}}"{{{(citation is null ? "" : ", " + citation)}}}},
          "recordPersons": [{"ref": "kid"}],
          "claims": []
        }
        """;

    [Fact]
    public async Task Fields_are_checked_against_the_template_and_the_row_keeps_its_version()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        TestDb testDb = new(connectionString);
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _, _) = await TestTokens.MintAsync(factory, TokenScope.ReadWrite);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        Guid treeId = await McpTestClient.CreateTreeAsync(client, ct);

        CallToolResult loaded = await McpTestClient.CallJsonAsync(client, "add_source_bundle", Bundle(treeId, "1"), ct);
        Assert.NotEqual(true, loaded.IsError);
        Assert.Equal(1, await testDb.CountAsync("""SELECT count(*) FROM "Sources" WHERE "TemplateVersion" = 1""", ct));
        Assert.Equal(1, await testDb.CountAsync("""SELECT count(*) FROM "Citations" WHERE "TemplateVersion" = 1""", ct));

        CallToolResult keyOnly = await McpTestClient.CallJsonAsync(
            client,
            "add_source_bundle",
            Bundle(treeId, "2", "\"templateKey\": \"parish_register\"", "\"templateKey\": \"marriage_entry\""),
            ct);
        Assert.NotEqual(true, keyOnly.IsError);
        Assert.Equal(2, await testDb.CountAsync("""SELECT count(*) FROM "Citations" WHERE "TemplateVersion" = 1""", ct));

        long sources = await testDb.CountAsync("""SELECT count(*) FROM "Sources" """, ct);
        long citations = await testDb.CountAsync("""SELECT count(*) FROM "Citations" """, ct);

        async Task AssertRefusedAsync(string bundle, string code)
        {
            await McpTestClient.AssertRefusedAsync(client, "add_source_bundle", bundle, code, ct);
            Assert.Equal(sources, await testDb.CountAsync("""SELECT count(*) FROM "Sources" """, ct));
            Assert.Equal(citations, await testDb.CountAsync("""SELECT count(*) FROM "Citations" """, ct));
        }

        await AssertRefusedAsync(Bundle(treeId, "3", "\"fields\": {\"parish\": \"X\"}"), "invalid_fields");
        await AssertRefusedAsync(Bundle(treeId, "4", citation: "\"fields\": {\"feeCura\": \"X\"}"), "invalid_fields");
        await AssertRefusedAsync(Bundle(treeId, "5", "\"templateKey\": \"nope\""), "unknown_template");
        await AssertRefusedAsync(Bundle(treeId, "6", citation: "\"templateKey\": \"nope\""), "unknown_template");
        await AssertRefusedAsync(Bundle(treeId, "7", "\"templateKey\": \"baptism_entry\""), "unknown_template");
        await AssertRefusedAsync(Bundle(treeId, "8", citation: "\"templateKey\": \"parish_register\""), "unknown_template");
        await AssertRefusedAsync(Bundle(treeId, "9", "\"templateKey\": \"parish_register\", \"fields\": {\"shelf\": \"3\"}"), "invalid_fields");
        await AssertRefusedAsync(Bundle(treeId, "10", "\"templateKey\": \"parish_register\", \"fields\": {\"parish\": 3}"), "invalid_fields");
        await AssertRefusedAsync(Bundle(treeId, "11", "\"templateKey\": \"parish_register\", \"fields\": {\"parish\": null}"), "invalid_fields");
        await AssertRefusedAsync(Bundle(treeId, "12", citation: "\"templateKey\": \"baptism_entry\", \"fields\": {\"parish\": \"X\"}"), "invalid_fields");
    }
}
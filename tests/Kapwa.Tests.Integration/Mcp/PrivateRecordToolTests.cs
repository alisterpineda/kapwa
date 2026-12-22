using System.Text.Json;

using ModelContextProtocol.Client;

using Xunit;

namespace Kapwa.Tests.Integration.Mcp;

public class PrivateRecordToolTests(PostgresFixture postgres)
{
    [Fact]
    public async Task An_update_that_does_not_mention_private_keeps_it()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using KapwaApiFactory factory = new(await postgres.CreateEmptyDatabaseAsync());
        (string token, _) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        JsonElement added = await McpTestClient.CallOkAsync(client, "add_citation", """
            {"source": {"title": "Burial register"}, "citation": {"locator": "no. 2"}, "names": [], "facts": [], "relationships": []}
            """, ct);
        Guid sourceId = added.GetProperty("sourceId").GetGuid();
        Guid citationId = added.GetProperty("citationId").GetGuid();
        Guid noteId = (await McpTestClient.CallOkAsync(client, "create_research_note", """{"title": "Who was buried?"}""", ct))
            .GetProperty("noteId").GetGuid();

        foreach ((string update, string read, string id, string change) in new[]
        {
            ("update_source", "get_source", $"\"sourceId\": \"{sourceId}\"", "\"title\": \"Burials\""),
            ("update_citation", "get_citation", $"\"citationId\": \"{citationId}\"", "\"notes\": \"Checked.\""),
            ("update_research_note", "get_research_note", $"\"noteId\": \"{noteId}\"", "\"title\": \"Who was buried first?\""),
        })
        {
            Assert.False(await IsPrivateAsync());
            await UpdateAsync("\"isPrivate\": true");
            Assert.True(await IsPrivateAsync());
            await UpdateAsync(change);
            Assert.True(await IsPrivateAsync());
            await UpdateAsync("\"isPrivate\": false");
            Assert.False(await IsPrivateAsync());

            async Task UpdateAsync(string value) => await McpTestClient.CallOkAsync(client, update, $"{{{id}, {value}}}", ct);

            async Task<bool> IsPrivateAsync() =>
                (await McpTestClient.CallOkAsync(client, read, $"{{{id}}}", ct)).GetProperty("isPrivate").GetBoolean();
        }
    }

    [Fact]
    public async Task A_source_a_citation_and_a_note_are_created_private()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using KapwaApiFactory factory = new(await postgres.CreateEmptyDatabaseAsync());
        (string token, _) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);

        JsonElement added = await McpTestClient.CallOkAsync(client, "add_citation", """
            {"source": {"title": "Family letters", "isPrivate": true}, "citation": {"locator": "no. 2", "isPrivate": true}, "names": [], "facts": [], "relationships": []}
            """, ct);
        JsonElement note = await McpTestClient.CallOkAsync(
            client, "create_research_note", """{"title": "Who wrote the letters?", "isPrivate": true}""", ct);

        JsonElement citation = await McpTestClient.CallOkAsync(
            client, "get_citation", $$$"""{"citationId": "{{{added.GetProperty("citationId").GetGuid()}}}"}""", ct);
        Assert.True(citation.GetProperty("isPrivate").GetBoolean());
        Assert.True(citation.GetProperty("source").GetProperty("isPrivate").GetBoolean());
        JsonElement read = await McpTestClient.CallOkAsync(
            client, "get_research_note", $$$"""{"noteId": "{{{note.GetProperty("noteId").GetGuid()}}}"}""", ct);
        Assert.True(read.GetProperty("isPrivate").GetBoolean());
    }
}

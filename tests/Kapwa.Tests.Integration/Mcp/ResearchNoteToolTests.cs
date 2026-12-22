using System.Text.Json;

using ModelContextProtocol.Client;

using Xunit;

namespace Kapwa.Tests.Integration.Mcp;

public class ResearchNoteToolTests(PostgresFixture postgres)
{
    [Fact]
    public async Task Research_note_tools_create_find_update_read_and_delete_a_note()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        Guid person = await McpTestClient.CreatePersonAsync(client, "Pedro Santos", ct);
        LoadedCitation baptism = await TestCitations.LoadBaptismAsync(client, ct);
        Guid burial = (await McpTestClient.CallOkAsync(client, "add_citation", """
            {"source": {"title": "Burial register"}, "citation": {"locator": "no. 2"}, "names": [], "facts": [], "relationships": []}
            """, ct)).GetProperty("citationId").GetGuid();

        JsonElement created = await McpTestClient.CallOkAsync(client, "create_research_note", $$$"""
            {"title": "Who were Pedro's parents?", "text": "Baptised in Maribojóc [1].", "date": "1891",
              "links": [{"personId": "{{{person}}}"}, {"citationId": "{{{baptism.CitationId}}}"}]}
            """, ct);
        Guid noteId = created.GetProperty("noteId").GetGuid();
        Assert.NotEqual(Guid.Empty, created.GetProperty("batchId").GetGuid());

        foreach (string filter in new[] { $$$"""{"personId": "{{{person}}}"}""", """{"query": "maribojoc"}""" })
        {
            JsonElement found = await McpTestClient.CallOkAsync(client, "find_research_notes", filter, ct);
            Assert.Equal(noteId, Assert.Single(found.GetProperty("results").EnumerateArray()).GetProperty("id").GetGuid());
        }

        JsonElement read = await ReadAsync();
        Assert.False(read.TryGetProperty("state", out _));
        JsonElement cited = Assert.Single(read.GetProperty("citations").EnumerateArray());
        Assert.Equal(1, cited.GetProperty("number").GetInt32());

        JsonElement updated = await McpTestClient.CallOkAsync(client, "update_research_note", $$$"""
            {"noteId": "{{{noteId}}}", "state": "closed", "removeLinkIds": ["{{{cited.GetProperty("linkId").GetGuid()}}}"],
              "addLinks": [{"citationId": "{{{burial}}}"}]}
            """, ct);
        Assert.NotEqual(Guid.Empty, updated.GetProperty("batchId").GetGuid());
        Assert.Equal(noteId, updated.GetProperty("id").GetGuid());

        read = await ReadAsync();
        Assert.Equal("closed", read.GetProperty("state").GetString());
        Assert.Equal("1891", read.GetProperty("date").GetString());
        Assert.Equal("Who were Pedro's parents?", read.GetProperty("untrusted").GetProperty("title").GetString());
        Assert.Equal("Baptised in Maribojóc [1].", read.GetProperty("untrusted").GetProperty("text").GetString());
        cited = Assert.Single(read.GetProperty("citations").EnumerateArray());
        Assert.Equal(2, cited.GetProperty("number").GetInt32());
        Assert.Equal(burial, cited.GetProperty("citationId").GetGuid());
        Assert.Single(read.GetProperty("people").EnumerateArray());

        await McpTestClient.AssertRefusedAsync(client, "update_research_note", $$$"""
            {"noteId": "{{{noteId}}}", "text": "Another answer.", "clear": ["text"]}
            """, "invalid_value", ct);
        Assert.Equal(read.GetRawText(), (await ReadAsync()).GetRawText());

        await McpTestClient.CallOkAsync(client, "update_research_note", $$$"""{"noteId": "{{{noteId}}}", "clear": ["date"]}""", ct);
        read = await ReadAsync();
        Assert.False(read.TryGetProperty("date", out _));
        Assert.Equal("closed", read.GetProperty("state").GetString());

        foreach (string refused in new[] { """{"states": ["done"]}""", """{"page": 0}""", """{"pageSize": 51}""" })
        {
            await McpTestClient.AssertRefusedAsync(client, "find_research_notes", refused, "invalid_value", ct);
        }

        JsonElement deleted = await McpTestClient.CallOkAsync(client, "delete_research_note", $$$"""{"noteId": "{{{noteId}}}"}""", ct);
        Assert.NotEqual(Guid.Empty, deleted.GetProperty("batchId").GetGuid());
        await McpTestClient.AssertRefusedAsync(
            client, "get_research_note", $$$"""{"noteId": "{{{noteId}}}"}""", "research_note_not_found", ct);

        Task<JsonElement> ReadAsync() => McpTestClient.CallOkAsync(client, "get_research_note", $$$"""{"noteId": "{{{noteId}}}"}""", ct);
    }
}

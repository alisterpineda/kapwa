using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

using Kapwa.Core.Model;

using ModelContextProtocol.Client;

using Xunit;

namespace Kapwa.Tests.Integration.Rest;

public class PrivateRecordTests(PostgresFixture postgres)
{
    [Fact]
    public async Task An_editor_marks_a_source_a_citation_and_a_note_private_and_reads_it_back()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, User editor) = await TestTokens.MintAsync(factory, role: UserRole.Editor);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, editor.Id);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);

        Guid sourceId = await WebTestClient.CreateAsync(web, "/api/sources", new { title = "Register" }, ct);

        async Task<JsonElement> PostAsync(string url, object body)
        {
            HttpResponseMessage response = await WebTestClient.SendJsonAsync(web, HttpMethod.Post, url, body, ct);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            return await response.Content.ReadFromJsonAsync<JsonElement>(ct);
        }

        async Task PutAsync(string url, object body)
        {
            HttpResponseMessage response = await WebTestClient.SendJsonAsync(web, HttpMethod.Put, url, body, ct);
            Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        }

        Guid citationId = (await PostAsync("/api/citations", new { sourceId, citation = new { locator = "no. 1" } })).GetProperty("citationId").GetGuid();
        Guid noteId = (await PostAsync("/api/research-notes", new { title = "Who were the parents?" })).GetProperty("id").GetGuid();

        async Task<bool> OnPageAsync(string url) => (await WebTestClient.GetOkAsync(web, url, ct)).GetProperty("isPrivate").GetBoolean();

        async Task<bool> InListAsync(string url, Guid id, string list = "results", string key = "id") =>
            (await WebTestClient.GetOkAsync(web, url, ct)).GetProperty(list).EnumerateArray()
                .Single(item => item.GetProperty(key).GetGuid() == id)
                .GetProperty("isPrivate").GetBoolean();

        async Task AssertAllAsync(bool isPrivate)
        {
            Assert.Equal(isPrivate, await OnPageAsync($"/api/sources/{sourceId}"));
            Assert.Equal(isPrivate, await OnPageAsync($"/api/citations/{citationId}"));
            Assert.Equal(isPrivate, await OnPageAsync($"/api/research-notes/{noteId}"));
        }

        Task<bool> CitationInListAsync() => InListAsync("/api/citations/list", citationId);
        Task<bool> CitationInRecentAsync() => InListAsync("/api/citations", citationId, key: "citationId");
        Task<bool> CitationOnSourcePageAsync() => InListAsync($"/api/sources/{sourceId}", citationId, "citations", "citationId");
        async Task<bool> SourceOnCitationPageAsync() =>
            (await WebTestClient.GetOkAsync(web, $"/api/citations/{citationId}", ct)).GetProperty("source").GetProperty("isPrivate").GetBoolean();

        Assert.False(await OnPageAsync($"/api/sources/{sourceId}"));
        Assert.False(await InListAsync("/api/sources/list", sourceId));
        Assert.False(await OnPageAsync($"/api/citations/{citationId}"));
        Assert.False(await SourceOnCitationPageAsync());
        Assert.False(await CitationInListAsync());
        Assert.False(await CitationInRecentAsync());
        Assert.False(await CitationOnSourcePageAsync());
        Assert.False(await OnPageAsync($"/api/research-notes/{noteId}"));
        Assert.False(await InListAsync("/api/research-notes/list", noteId));

        await PutAsync($"/api/sources/{sourceId}", new { title = "Register", isPrivate = true });
        Assert.True(await OnPageAsync($"/api/sources/{sourceId}"));
        Assert.True(await InListAsync("/api/sources/list", sourceId));
        Assert.True(await SourceOnCitationPageAsync());
        Assert.False(await OnPageAsync($"/api/citations/{citationId}"));
        Assert.True(await CitationInListAsync());
        Assert.True(await CitationInRecentAsync());
        Assert.True(await CitationOnSourcePageAsync());

        await PutAsync($"/api/sources/{sourceId}", new { title = "Register", isPrivate = false });
        await PutAsync($"/api/citations/{citationId}", new { citation = new { locator = "no. 1", isPrivate = true } });
        Assert.True(await OnPageAsync($"/api/citations/{citationId}"));
        Assert.False(await SourceOnCitationPageAsync());
        Assert.True(await CitationInListAsync());
        Assert.True(await CitationInRecentAsync());
        Assert.True(await CitationOnSourcePageAsync());

        await PutAsync($"/api/research-notes/{noteId}", new { title = "Who were the parents?", isPrivate = true });
        Assert.True(await OnPageAsync($"/api/research-notes/{noteId}"));
        Assert.True(await InListAsync("/api/research-notes/list", noteId));

        // A change that does not mention it keeps what is stored.
        await PutAsync($"/api/sources/{sourceId}", new { title = "Register", isPrivate = true });
        await McpTestClient.CallOkAsync(client, "update_source", $$$"""{"sourceId": "{{{sourceId}}}", "title": "Parish register"}""", ct);
        await McpTestClient.CallOkAsync(client, "update_citation", $$$"""{"citationId": "{{{citationId}}}", "notes": "checked"}""", ct);
        await McpTestClient.CallOkAsync(client, "update_research_note", $$$"""{"noteId": "{{{noteId}}}", "text": "Not yet known."}""", ct);
        await AssertAllAsync(isPrivate: true);

        await PutAsync($"/api/sources/{sourceId}", new { title = "Register" });
        await PutAsync($"/api/citations/{citationId}", new { citation = new { locator = "no. 2" } });
        await PutAsync($"/api/research-notes/{noteId}", new { title = "Who were they?" });
        await AssertAllAsync(isPrivate: true);

        await PutAsync($"/api/sources/{sourceId}", new { title = "Register", isPrivate = false });
        await PutAsync($"/api/citations/{citationId}", new { citation = new { locator = "no. 2", isPrivate = false } });
        await PutAsync($"/api/research-notes/{noteId}", new { title = "Who were they?", isPrivate = false });
        await AssertAllAsync(isPrivate: false);
    }
}

using System.Text.Json;

using Kapwa.Core.Model;

using ModelContextProtocol.Client;

using Xunit;

namespace Kapwa.Tests;

public class McpGetSourceTests(PostgresFixture postgres)
{
    [Fact]
    public async Task Get_source_returns_the_source_s_files_with_their_holdings_and_holdings_without_files()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, User user) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);
        Guid citationId = await TestMedia.LoadCitationAsync(client, ct);

        JsonElement citation = await WebTestClient.GetOkAsync(web, $"/api/citations/{citationId}", ct);
        Guid sourceId = citation.GetProperty("source").GetProperty("id").GetGuid();
        HttpResponseMessage saved = await WebTestClient.SendJsonAsync(
            web, HttpMethod.Put, $"/api/sources/{sourceId}", new { title = "Register", holdings = new[] { new { repositoryName = "Register Archive" }, new { repositoryName = "Parish office" } } }, ct);
        Assert.Equal(System.Net.HttpStatusCode.NoContent, saved.StatusCode);
        Guid[] holdings = (await WebTestClient.GetOkAsync(web, $"/api/sources/{sourceId}", ct)).GetProperty("holdings").EnumerateArray().Select(h => h.GetProperty("id").GetGuid()).ToArray();

        Guid ten = await TestMedia.UploadToSourceAsync(web, sourceId, holdings[0], "%PDF-1.7 ten"u8.ToArray(), "scan 10.png", ct);
        Guid nine = await TestMedia.UploadToSourceAsync(web, sourceId, holdings[0], "%PDF-1.7 nine"u8.ToArray(), "scan 9.png", ct);
        await TestMedia.UploadToSourceAsync(web, sourceId, holdings[1], "%PDF-1.7 nine"u8.ToArray(), "scan 9.png", ct);
        Guid letter = await TestMedia.UploadToSourceAsync(web, sourceId, null, "%PDF-1.7 letter"u8.ToArray(), "letter.pdf", ct);

        JsonElement read = await McpTestClient.CallOkAsync(client, "get_source", JsonSerializer.Serialize(new { sourceId }), ct);

        Assert.Equal(sourceId, read.GetProperty("id").GetGuid());
        Assert.Equal("Register", read.GetProperty("untrusted").GetProperty("title").GetString());
        JsonElement[] heldAt = read.GetProperty("holdings").EnumerateArray().ToArray();
        Assert.Equal(holdings, heldAt.Select(h => h.GetProperty("id").GetGuid()).ToArray());
        Assert.Equal(["Register Archive", "Parish office"], heldAt.Select(h => h.GetProperty("untrusted").GetProperty("repositoryName").GetString()).ToArray());
        Assert.All(heldAt, h => Assert.False(h.TryGetProperty("files", out _)));

        JsonElement[] files = read.GetProperty("files").EnumerateArray().ToArray();
        Assert.Equal([letter, nine, ten], files.Select(f => f.GetProperty("mediaId").GetGuid()).ToArray());
        Assert.Equal(["letter.pdf", "scan 9.png", "scan 10.png"], files.Select(f => f.GetProperty("untrusted").GetProperty("fileName").GetString()).ToArray());
        Assert.Equal("application/pdf", files[0].GetProperty("contentType").GetString());
        Assert.All(files, f => Assert.Equal(sourceId, f.GetProperty("sourceId").GetGuid()));
        Assert.Equal<Guid[][]>(
            [[], [holdings[0], holdings[1]], [holdings[0]]],
            files.Select(f => f.GetProperty("holdingIds").EnumerateArray().Select(h => h.GetGuid()).ToArray()).ToArray());

        JsonElement listed = Assert.Single(read.GetProperty("citations").EnumerateArray());
        Assert.Equal(citationId, listed.GetProperty("citationId").GetGuid());
        Assert.Equal("no. 1", listed.GetProperty("untrusted").GetProperty("locator").GetString());

        await McpTestClient.AssertRefusedAsync(client, "get_source", JsonSerializer.Serialize(new { sourceId = Guid.NewGuid() }), "source_not_found", ct);
    }
}

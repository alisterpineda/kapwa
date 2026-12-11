using System.Text.Json;

using Kapwa.Core.Model;

using ModelContextProtocol.Client;

using Xunit;

namespace Kapwa.Tests;

public class McpGetSourceTests(PostgresFixture postgres)
{
    [Fact]
    public async Task Get_source_returns_the_source_with_each_holding_s_files_and_its_citations()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, User user) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);
        Guid citationId = await TestMedia.LoadCitationAsync(client, ct);

        JsonElement citation = await WebTestClient.GetOkAsync(web, $"/api/citations/{citationId}", ct);
        JsonElement source = citation.GetProperty("source");
        Guid sourceId = source.GetProperty("id").GetGuid();
        Guid holdingId = Assert.Single(source.GetProperty("holdings").EnumerateArray()).GetProperty("id").GetGuid();

        Guid mediaId = await TestMedia.UploadToHoldingAsync(web, holdingId, "%PDF-1.7 register"u8.ToArray(), "register.pdf", ct);

        JsonElement read = await McpTestClient.CallOkAsync(client, "get_source", JsonSerializer.Serialize(new { sourceId }), ct);

        Assert.Equal(sourceId, read.GetProperty("id").GetGuid());
        Assert.Equal("Register", read.GetProperty("untrusted").GetProperty("title").GetString());
        JsonElement holding = Assert.Single(read.GetProperty("holdings").EnumerateArray());
        Assert.Equal(holdingId, holding.GetProperty("id").GetGuid());
        Assert.Equal("Register Archive", holding.GetProperty("untrusted").GetProperty("repositoryName").GetString());
        JsonElement file = Assert.Single(holding.GetProperty("files").EnumerateArray());
        Assert.Equal(mediaId, file.GetProperty("mediaId").GetGuid());
        Assert.Equal("application/pdf", file.GetProperty("contentType").GetString());
        Assert.Equal("register.pdf", file.GetProperty("untrusted").GetProperty("fileName").GetString());
        JsonElement listed = Assert.Single(read.GetProperty("citations").EnumerateArray());
        Assert.Equal(citationId, listed.GetProperty("citationId").GetGuid());
        Assert.Equal("no. 1", listed.GetProperty("untrusted").GetProperty("locator").GetString());

        await McpTestClient.AssertRefusedAsync(client, "get_source", JsonSerializer.Serialize(new { sourceId = Guid.NewGuid() }), "source_not_found", ct);
    }
}

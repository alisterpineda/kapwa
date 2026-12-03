using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

using Kapwa.Core.Model;

using ModelContextProtocol.Client;

using Xunit;

namespace Kapwa.Tests;

public class RestMediaTests(PostgresFixture postgres)
{
    [Fact]
    public async Task An_image_is_served_with_its_type_and_safe_headers_to_any_signed_in_user()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, User owner, _) = await TestTokens.MintAsync(factory, TokenScope.ReadWrite);
        (_, User stranger, _) = await TestTokens.MintAsync(factory, TokenScope.ReadWrite);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        Guid citationId = await TestMedia.LoadCitationAsync(client, ct);
        byte[] png = TestMedia.Png();
        JsonElement attached = await McpTestClient.CallOkAsync(
            client,
            "attach_media",
            JsonSerializer.Serialize(new { citationId, data = Convert.ToBase64String(png) }),
            ct);
        Guid mediaId = attached.GetProperty("mediaId").GetGuid();

        using HttpClient web = await WebTestClient.SignedInAsync(factory, owner.Id);
        HttpResponseMessage served = await web.GetAsync($"/api/media/{mediaId}", ct);
        Assert.Equal(HttpStatusCode.OK, served.StatusCode);
        Assert.Equal(png, await served.Content.ReadAsByteArrayAsync(ct));
        Assert.Equal("image/png", served.Content.Headers.ContentType?.MediaType);
        Assert.Equal("nosniff", Assert.Single(served.Headers.GetValues("X-Content-Type-Options")));
        Assert.Equal("inline", served.Content.Headers.ContentDisposition?.DispositionType);
        Assert.True(served.Headers.CacheControl?.Private);
        Assert.Equal(TimeSpan.FromHours(1), served.Headers.CacheControl?.MaxAge);
        Assert.Equal("default-src 'none'", Assert.Single(served.Headers.GetValues("Content-Security-Policy")));

        using HttpClient anonymous = WebTestClient.Anonymous(factory);
        HttpResponseMessage refused = await anonymous.GetAsync($"/api/media/{mediaId}", ct);
        Assert.Equal(HttpStatusCode.Unauthorized, refused.StatusCode);
        Assert.False((await refused.Content.ReadAsByteArrayAsync(ct)).AsSpan().IndexOf(TestMedia.PngSignature) >= 0);

        using HttpClient other = await WebTestClient.SignedInAsync(factory, stranger.Id);
        HttpResponseMessage servedToOther = await other.GetAsync($"/api/media/{mediaId}", ct);
        Assert.Equal(HttpStatusCode.OK, servedToOther.StatusCode);
        Assert.Equal(png, await servedToOther.Content.ReadAsByteArrayAsync(ct));
        await AssertNotFoundAsync(web, $"/api/media/{Guid.NewGuid()}", ct);
    }

    private static async Task AssertNotFoundAsync(HttpClient web, string url, CancellationToken ct)
    {
        HttpResponseMessage response = await web.GetAsync(url, ct);
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("media_not_found", (await response.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString());
    }
}
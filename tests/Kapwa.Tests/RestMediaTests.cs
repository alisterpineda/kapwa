using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

using Kapwa.Core.Media;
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

    [Fact]
    public async Task An_image_is_uploaded_to_a_citation_under_the_rules_of_attach_media()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, User user, _) = await TestTokens.MintAsync(factory, TokenScope.ReadWrite);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        Guid citationId = await TestMedia.LoadCitationAsync(client, ct);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);

        Task<HttpResponseMessage> UploadAsync(Guid citation, byte[] bytes, string contentType, string query = "", bool withToken = true) =>
            SendBytesAsync(web, $"/api/citations/{citation}/media{query}", bytes, contentType, withToken, ct);

        byte[] png = TestMedia.Png();
        HttpResponseMessage first = await UploadAsync(citationId, png, "image/png", "?caption=folio%20153");
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        JsonElement created = await first.Content.ReadFromJsonAsync<JsonElement>(ct);
        Assert.True(created.GetProperty("created").GetBoolean());
        Guid mediaId = created.GetProperty("id").GetGuid();

        JsonElement citation = await WebTestClient.GetOkAsync(web, $"/api/citations/{citationId}", ct);
        JsonElement media = Assert.Single(citation.GetProperty("media").EnumerateArray());
        Assert.Equal(mediaId, media.GetProperty("mediaId").GetGuid());
        Assert.Equal("image/png", media.GetProperty("contentType").GetString());
        Assert.Equal("folio 153", media.GetProperty("untrusted").GetProperty("caption").GetString());
        HttpResponseMessage served = await web.GetAsync($"/api/media/{mediaId}", ct);
        Assert.Equal(png, await served.Content.ReadAsByteArrayAsync(ct));

        JsonElement again = await (await UploadAsync(citationId, png, "image/png")).Content.ReadFromJsonAsync<JsonElement>(ct);
        Assert.False(again.GetProperty("created").GetBoolean());
        Assert.Equal(mediaId, again.GetProperty("id").GetGuid());

        await AssertRejectedAsync(await UploadAsync(citationId, "not an image"u8.ToArray(), "image/png"), "unsupported_media_type");
        await AssertRejectedAsync(await UploadAsync(citationId, [], "image/png"), "invalid_media");
        byte[] tooLarge = TestMedia.Png((int)MediaSniffer.MaxBytes + 1 - TestMedia.PngSignature.Length);
        await AssertRejectedAsync(await UploadAsync(citationId, tooLarge, "image/png"), "media_too_large");

        HttpResponseMessage unknown = await UploadAsync(Guid.NewGuid(), png, "image/png");
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        Assert.Equal("record_not_found", (await unknown.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString());

        byte[] other = TestMedia.Png(32);
        await AssertRejectedAsync(await UploadAsync(citationId, other, "image/png", withToken: false), "antiforgery_failed");
        JsonElement after = await WebTestClient.GetOkAsync(web, $"/api/citations/{citationId}", ct);
        Assert.Single(after.GetProperty("media").EnumerateArray());

        async Task AssertRejectedAsync(HttpResponseMessage response, string code)
        {
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Equal(code, (await response.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString());
        }
    }

    [Fact]
    public async Task An_image_is_uploaded_to_the_copy_named_by_its_id_when_the_citation_has_several()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, User user, _) = await TestTokens.MintAsync(factory, TokenScope.ReadWrite);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);
        Guid citationId = (await McpTestClient.CallOkAsync(
            client,
            "add_source_bundle",
            """
            {
              "source": {"title": "Register Two Copies"},
              "citation": {"externalId": {"system": "familysearch", "value": "1:1:UPLOAD"}, "repositories": [{"repositoryName": "Archive A"}, {"repositoryName": "Parish B"}]},
              "names": [{"ref": "a"}]
            }
            """,
            ct)).GetProperty("citationId").GetGuid();
        JsonElement before = await WebTestClient.GetOkAsync(web, $"/api/citations/{citationId}", ct);
        Guid parish = before.GetProperty("repositories").EnumerateArray()
            .Single(r => r.GetProperty("untrusted").GetProperty("repositoryName").GetString() == "Parish B").GetProperty("id").GetGuid();

        HttpResponseMessage unnamed = await SendBytesAsync(web, $"/api/citations/{citationId}/media", TestMedia.Png(), "image/png", true, ct);
        Assert.Equal(HttpStatusCode.BadRequest, unnamed.StatusCode);
        Assert.Equal("repository_required", (await unnamed.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString());

        HttpResponseMessage named = await SendBytesAsync(web, $"/api/citations/{citationId}/media?citationHoldingId={parish}", TestMedia.Png(), "image/png", true, ct);
        Assert.Equal(HttpStatusCode.OK, named.StatusCode);
        JsonElement after = await WebTestClient.GetOkAsync(web, $"/api/citations/{citationId}", ct);
        Assert.Equal(parish, Assert.Single(after.GetProperty("media").EnumerateArray()).GetProperty("citationHoldingId").GetGuid());
    }

    // Sends the bytes as the page does: the file is the request body and the antiforgery token goes in the header.
    private static Task<HttpResponseMessage> SendBytesAsync(
        HttpClient web, string url, byte[] bytes, string contentType, bool withToken, CancellationToken ct)
    {
        ByteArrayContent content = new(bytes);
        content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue(contentType);
        return WebTestClient.SendAsync(web, HttpMethod.Post, url, content, withToken, ct);
    }

    private static async Task AssertNotFoundAsync(HttpClient web, string url, CancellationToken ct)
    {
        HttpResponseMessage response = await web.GetAsync(url, ct);
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("media_not_found", (await response.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString());
    }
}
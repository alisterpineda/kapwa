using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;

using Kapwa.Core.Model;

using SkiaSharp;

using Xunit;

namespace Kapwa.Tests.Integration.Rest;

public class ThumbnailTests(PostgresFixture postgres)
{
    [Fact]
    public async Task A_source_file_s_small_thumbnail_is_served_as_webp_with_long_lived_private_caching()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User user) = await TestTokens.MintAsync(factory);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);
        (Guid sourceId, _) = await MediaTests.CreateSourceAsync(web, [], ct);
        byte[] jpeg = TestImages.Image(1200, 800, SKEncodedImageFormat.Jpeg);
        Guid mediaId = await TestMedia.UploadToSourceAsync(web, sourceId, null, jpeg, "folio.jpg", ct);

        HttpResponseMessage served = await web.GetAsync($"/api/media/{mediaId}/thumbnail/small", ct);

        Assert.Equal(HttpStatusCode.OK, served.StatusCode);
        Assert.Equal("image/webp", served.Content.Headers.ContentType?.MediaType);
        using SKCodec codec = SKCodec.Create(new MemoryStream(await served.Content.ReadAsByteArrayAsync(ct)));
        Assert.Equal(SKEncodedImageFormat.Webp, codec.EncodedFormat);
        Assert.Equal((320, 213), (codec.Info.Width, codec.Info.Height));
        Assert.True(served.Headers.CacheControl?.Private);
        Assert.Equal(TimeSpan.FromDays(365), served.Headers.CacheControl?.MaxAge);
        Assert.Contains(served.Headers.CacheControl?.Extensions ?? [], e => e.Name == "immutable");
        Assert.Equal("nosniff", Assert.Single(served.Headers.GetValues("X-Content-Type-Options")));
        Assert.Equal("inline", served.Content.Headers.ContentDisposition?.DispositionType);
        Assert.Equal("default-src 'none'", Assert.Single(served.Headers.GetValues("Content-Security-Policy")));

        string sha256 = Convert.ToHexStringLower(SHA256.HashData(jpeg));
        Assert.True(File.Exists(Path.Combine(factory.CachePath, "thumbnails", sha256[..2], $"{sha256}-small.webp")));
    }

    [Fact]
    public async Task A_citation_image_has_a_small_thumbnail_too()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, User user) = await TestTokens.MintAsync(factory);
        await using ModelContextProtocol.Client.McpClient client = await McpTestClient.ConnectAsync(factory, token);
        Guid citationId = await TestMedia.LoadCitationAsync(client, ct);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);
        Guid mediaId = await TestMedia.UploadToCitationAsync(web, citationId, TestImages.Image(900, 600, SKEncodedImageFormat.Png), ct);

        HttpResponseMessage served = await web.GetAsync($"/api/media/{mediaId}/thumbnail/small", ct);

        Assert.Equal(HttpStatusCode.OK, served.StatusCode);
        Assert.Equal("image/webp", served.Content.Headers.ContentType?.MediaType);
        using SKCodec codec = SKCodec.Create(new MemoryStream(await served.Content.ReadAsByteArrayAsync(ct)));
        Assert.Equal((320, 213), (codec.Info.Width, codec.Info.Height));
    }

    [Fact]
    public async Task A_file_with_no_thumbnail_and_an_unknown_id_answer_not_found()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User user) = await TestTokens.MintAsync(factory);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);
        (Guid sourceId, _) = await MediaTests.CreateSourceAsync(web, [], ct);
        Guid pdfId = await TestMedia.UploadToSourceAsync(web, sourceId, null, "%PDF-1.4\n%%EOF"u8.ToArray(), "register.pdf", ct);

        await AssertNotFoundAsync(web, $"/api/media/{pdfId}/thumbnail/small", "no_thumbnail", ct);
        await AssertNotFoundAsync(web, $"/api/media/{Guid.NewGuid()}/thumbnail/small", "media_not_found", ct);
    }

    [Fact]
    public async Task The_thumbnail_takes_the_same_read_access_as_the_file()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User user) = await TestTokens.MintAsync(factory);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);
        (Guid sourceId, _) = await MediaTests.CreateSourceAsync(web, [], ct);
        Guid mediaId = await TestMedia.UploadToSourceAsync(web, sourceId, null, TestImages.Image(400, 300, SKEncodedImageFormat.Png), "folio.png", ct);

        using HttpClient anonymous = WebTestClient.Anonymous(factory);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync($"/api/media/{mediaId}", ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync($"/api/media/{mediaId}/thumbnail/small", ct)).StatusCode);
    }

    private static async Task AssertNotFoundAsync(HttpClient web, string url, string code, CancellationToken ct)
    {
        HttpResponseMessage response = await web.GetAsync(url, ct);
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal(code, (await response.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString());
    }
}

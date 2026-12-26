using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

using Kapwa.Core.Model;

using Microsoft.AspNetCore.Mvc.Testing;

using Xunit;

namespace Kapwa.Tests.Integration.Host;

// How the built web app's files are sent: compressed, and kept by the browser when their names carry a hash. The requests
// are https, as they are behind a proxy, where only static files may be compressed.
public class WebAppFileTests(PostgresFixture postgres)
{
    private const string Https = "https://kapwa.test";
    private const string Browser = "gzip, deflate, br, zstd";
    private const string ScriptPath = "/main-J4XASSKL.js";

    private static readonly string Script = string.Concat(Enumerable.Repeat("console.log('kapwa');\n", 500));
    private static readonly string Page = $"<html><body><app-root></app-root>{new string(' ', 2000)}</body></html>";

    [Theory]
    [InlineData(Browser, "br")]
    [InlineData("gzip", "gzip")]
    [InlineData("identity", null)]
    [InlineData(null, null)]
    public async Task A_script_is_compressed_the_way_the_client_accepts(string? accepted, string? encoding)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using TestWebRoot webRoot = await WebRootAsync(ct);
        await using KapwaApiFactory factory = new(postgres.ConnectionString);
        await using WebApplicationFactory<Program> hosted = webRoot.ServedBy(factory);
        using HttpClient client = WebTestClient.Anonymous(hosted, Https);

        HttpResponseMessage response = await GetAsync(client, ScriptPath, accepted, ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/javascript", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal(encoding is null ? [] : [encoding], response.Content.Headers.ContentEncoding);
        byte[] sent = await response.Content.ReadAsByteArrayAsync(ct);
        Assert.Equal(encoding is null, sent.Length == Script.Length);
        Assert.Equal(Script, Unpack(sent, encoding));
    }

    [Fact]
    public async Task Stylesheets_pages_and_svg_images_are_compressed_and_png_images_are_not()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using TestWebRoot webRoot = await WebRootAsync(ct);
        await using KapwaApiFactory factory = new(postgres.ConnectionString);
        await using WebApplicationFactory<Program> hosted = webRoot.ServedBy(factory);
        using HttpClient client = WebTestClient.Anonymous(hosted, Https);

        foreach (string url in new[] { "/styles-Z7OYAKLU.css", "/favicon.svg", "/", "/persons/abc", "/index.html" })
        {
            HttpResponseMessage response = await GetAsync(client, url, Browser, ct);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal(["br"], response.Content.Headers.ContentEncoding);
        }

        Assert.Empty((await GetAsync(client, "/icon-maskable-512.png", Browser, ct)).Content.Headers.ContentEncoding);
    }

    [Fact]
    public async Task An_api_answer_and_a_media_download_are_never_compressed()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using KapwaApiFactory factory = new(await postgres.CreateEmptyDatabaseAsync());
        (_, User editor) = await TestTokens.MintAsync(factory);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, editor.Id, Https);
        (Guid sourceId, Guid[] holdings) = await Rest.MediaTests.CreateSourceAsync(web, ["Archive A"], ct);
        byte[] file = [.. "%PDF-1.7 "u8, .. new byte[5000]];
        Guid document = await TestMedia.UploadToSourceAsync(web, sourceId, holdings[0], file, "letter.pdf", ct);

        HttpResponseMessage answer = await GetAsync(web, $"/api/sources/{sourceId}", Browser, ct);
        Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
        Assert.Equal("application/json", answer.Content.Headers.ContentType?.MediaType);
        Assert.Empty(answer.Content.Headers.ContentEncoding);
        Assert.Equal(JsonValueKind.Object, JsonDocument.Parse(await answer.Content.ReadAsStringAsync(ct)).RootElement.ValueKind);

        HttpResponseMessage download = await GetAsync(web, $"/api/media/{document}", Browser, ct);
        Assert.Equal(HttpStatusCode.OK, download.StatusCode);
        Assert.Empty(download.Content.Headers.ContentEncoding);
        Assert.Equal(file, await download.Content.ReadAsByteArrayAsync(ct));
    }

    [Fact]
    public async Task Only_a_file_with_a_hash_in_its_name_is_kept_for_good()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using TestWebRoot webRoot = await WebRootAsync(ct);
        await using KapwaApiFactory factory = new(postgres.ConnectionString);
        await using WebApplicationFactory<Program> hosted = webRoot.ServedBy(factory);
        using HttpClient client = WebTestClient.Anonymous(hosted, Https);

        foreach (string url in new[] { ScriptPath, "/styles-Z7OYAKLU.css", "/chunk-B-igiiqF.js", "/chunk-hBTv5M_f.js" })
        {
            HttpResponseMessage response = await GetAsync(client, url, Browser, ct);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("public, max-age=31536000, immutable", Assert.Single(response.Headers.GetValues("Cache-Control")));
        }

        foreach (string url in new[] { "/app.js", "/user-settings.js", "/icon-maskable-512.png", "/assets/chunk-B1q-xeIr.js" })
        {
            HttpResponseMessage response = await GetAsync(client, url, Browser, ct);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.False(response.Headers.Contains("Cache-Control"), $"{url} says how long to keep it.");
        }
    }

    // An open tab finds a new version by comparing the page it is served with its own, so no copy may be used unchecked.
    [Theory]
    [InlineData("/")]
    [InlineData("/persons/abc")]
    [InlineData("/index.html")]
    public async Task The_page_is_checked_with_the_server_at_every_address(string url)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using TestWebRoot webRoot = await WebRootAsync(ct);
        await using KapwaApiFactory factory = new(postgres.ConnectionString);
        await using WebApplicationFactory<Program> hosted = webRoot.ServedBy(factory);
        using HttpClient client = WebTestClient.Anonymous(hosted, Https);

        HttpResponseMessage response = await GetAsync(client, url, null, ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(Page, await response.Content.ReadAsStringAsync(ct));
        Assert.Equal("no-cache", Assert.Single(response.Headers.GetValues("Cache-Control")));
    }

    // A tab left open across an upgrade asks for a script the new build no longer has.
    [Fact]
    public async Task A_missing_script_is_refused_and_never_kept_or_answered_with_the_page()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using TestWebRoot webRoot = await WebRootAsync(ct);
        await using KapwaApiFactory factory = new(await postgres.CreateEmptyDatabaseAsync());
        await using WebApplicationFactory<Program> hosted = webRoot.ServedBy(factory);
        (_, User editor) = await TestTokens.MintAsync(factory);
        using HttpClient signedIn = await WebTestClient.SignedInAsync(hosted, editor.Id, Https);
        using HttpClient anonymous = WebTestClient.Anonymous(hosted, Https);

        foreach ((HttpClient client, HttpStatusCode status) in new[] { (signedIn, HttpStatusCode.NotFound), (anonymous, HttpStatusCode.Unauthorized) })
        {
            HttpResponseMessage response = await GetAsync(client, "/chunk-AAAAAAAA.js", null, ct);
            Assert.Equal(status, response.StatusCode);
            Assert.DoesNotContain("immutable", response.Headers.CacheControl?.ToString() ?? "");
            Assert.DoesNotContain("<app-root>", await response.Content.ReadAsStringAsync(ct));
        }
    }

    [Fact]
    public async Task A_range_is_sent_plain_and_an_unchanged_script_is_not_sent_again()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using TestWebRoot webRoot = await WebRootAsync(ct);
        await using KapwaApiFactory factory = new(postgres.ConnectionString);
        await using WebApplicationFactory<Program> hosted = webRoot.ServedBy(factory);
        using HttpClient client = WebTestClient.Anonymous(hosted, Https);

        HttpResponseMessage range = await GetAsync(client, ScriptPath, Browser, ct, h => h.Range = new RangeHeaderValue(5, 1004));
        Assert.Equal(HttpStatusCode.PartialContent, range.StatusCode);
        Assert.Empty(range.Content.Headers.ContentEncoding);
        Assert.Equal(Script[5..1005], await range.Content.ReadAsStringAsync(ct));

        HttpResponseMessage first = await GetAsync(client, ScriptPath, Browser, ct);
        Assert.Equal(["br"], first.Content.Headers.ContentEncoding);
        EntityTagHeaderValue tag = Assert.IsType<EntityTagHeaderValue>(first.Headers.ETag);
        HttpResponseMessage again = await GetAsync(client, ScriptPath, Browser, ct, h => h.IfNoneMatch.Add(tag));
        Assert.Equal(HttpStatusCode.NotModified, again.StatusCode);
        Assert.Empty(await again.Content.ReadAsByteArrayAsync(ct));
    }

    // Files named as an Angular build names them, with some beside them that carry no hash.
    private static async Task<TestWebRoot> WebRootAsync(CancellationToken ct)
    {
        TestWebRoot webRoot = new();
        Directory.CreateDirectory(Path.Combine(webRoot.Path, "assets"));
        await webRoot.WriteAsync("index.html", Page, ct);
        await webRoot.WriteAsync("styles-Z7OYAKLU.css", string.Concat(Enumerable.Repeat("p { margin: 0 }\n", 500)), ct);
        await webRoot.WriteAsync("favicon.svg", $"<svg xmlns=\"http://www.w3.org/2000/svg\">{new string(' ', 2000)}</svg>", ct);
        await webRoot.WriteAsync("icon-maskable-512.png", new string(' ', 2000), ct);
        foreach (string name in new[] { ScriptPath[1..], "chunk-B-igiiqF.js", "chunk-hBTv5M_f.js", "app.js", "user-settings.js", "assets/chunk-B1q-xeIr.js" })
        {
            await webRoot.WriteAsync(name, Script, ct);
        }

        return webRoot;
    }

    // The test client accepts no encoding unless told to, and unpacks nothing.
    private static async Task<HttpResponseMessage> GetAsync(
        HttpClient client, string url, string? accepted, CancellationToken ct, Action<HttpRequestHeaders>? configure = null)
    {
        using HttpRequestMessage request = new(HttpMethod.Get, url);
        if (accepted is not null)
        {
            request.Headers.Add("Accept-Encoding", accepted);
        }

        configure?.Invoke(request.Headers);
        return await client.SendAsync(request, ct);
    }

    private static string Unpack(byte[] sent, string? encoding)
    {
        using MemoryStream packed = new(sent);
        using Stream plain = encoding switch
        {
            "br" => new BrotliStream(packed, CompressionMode.Decompress),
            "gzip" => new GZipStream(packed, CompressionMode.Decompress),
            _ => packed,
        };
        using StreamReader reader = new(plain, Encoding.UTF8);
        return reader.ReadToEnd();
    }
}
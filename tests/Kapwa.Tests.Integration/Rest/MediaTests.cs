using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;

using Kapwa.Core;
using Kapwa.Core.Media;
using Kapwa.Core.Model;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using ModelContextProtocol.Client;

using Xunit;

namespace Kapwa.Tests.Integration.Rest;

public class MediaTests(PostgresFixture postgres)
{
    [Fact]
    public async Task An_image_is_served_with_its_type_and_safe_headers_to_any_signed_in_user()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, User owner) = await TestTokens.MintAsync(factory);
        (_, User stranger) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        Guid citationId = await TestMedia.LoadCitationAsync(client, ct);
        byte[] png = TestImages.Png();
        JsonElement attached = await McpTestClient.CallOkAsync(
            client,
            "attach_citation_image",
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
        Assert.False((await refused.Content.ReadAsByteArrayAsync(ct)).AsSpan().IndexOf(TestImages.PngSignature) >= 0);

        using HttpClient other = await WebTestClient.SignedInAsync(factory, stranger.Id);
        HttpResponseMessage servedToOther = await other.GetAsync($"/api/media/{mediaId}", ct);
        Assert.Equal(HttpStatusCode.OK, servedToOther.StatusCode);
        Assert.Equal(png, await servedToOther.Content.ReadAsByteArrayAsync(ct));
        await AssertNotFoundAsync(web, $"/api/media/{Guid.NewGuid()}", ct);
    }

    [Fact]
    public async Task An_image_is_uploaded_to_a_citation_under_the_rules_of_attach_citation_image()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, User user) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        Guid citationId = await TestMedia.LoadCitationAsync(client, ct);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);

        Task<HttpResponseMessage> UploadAsync(Guid citation, byte[] bytes, string contentType, string query = "", bool withToken = true) =>
            WebTestClient.SendBytesAsync(web, $"/api/citations/{citation}/media{query}", bytes, contentType, withToken, ct);

        byte[] png = TestImages.Png();
        HttpResponseMessage first = await UploadAsync(citationId, png, "image/png", "?name=folio%20153");
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        JsonElement created = await first.Content.ReadFromJsonAsync<JsonElement>(ct);
        Assert.True(created.GetProperty("created").GetBoolean());
        Guid mediaId = created.GetProperty("id").GetGuid();

        JsonElement citation = await WebTestClient.GetOkAsync(web, $"/api/citations/{citationId}", ct);
        JsonElement media = Assert.Single(citation.GetProperty("media").EnumerateArray());
        Assert.Equal(mediaId, media.GetProperty("mediaId").GetGuid());
        Assert.Equal("image/png", media.GetProperty("contentType").GetString());
        Assert.Equal("folio 153", media.GetProperty("untrusted").GetProperty("name").GetString());
        HttpResponseMessage served = await web.GetAsync($"/api/media/{mediaId}", ct);
        Assert.Equal(png, await served.Content.ReadAsByteArrayAsync(ct));

        JsonElement again = await (await UploadAsync(citationId, png, "image/png")).Content.ReadFromJsonAsync<JsonElement>(ct);
        Assert.False(again.GetProperty("created").GetBoolean());
        Assert.Equal(mediaId, again.GetProperty("id").GetGuid());

        await AssertRejectedAsync(await UploadAsync(citationId, "not an image"u8.ToArray(), "image/png"), "unsupported_media_type");
        await AssertRejectedAsync(await UploadAsync(citationId, [], "image/png"), "invalid_media");
        byte[] tooLarge = TestImages.Png((int)MediaSniffer.MaxBytes + 1 - TestImages.PngSignature.Length);
        await AssertRejectedAsync(await UploadAsync(citationId, tooLarge, "image/png"), "media_too_large");

        HttpResponseMessage unknown = await UploadAsync(Guid.NewGuid(), png, "image/png");
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        Assert.Equal("record_not_found", (await unknown.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString());

        byte[] other = TestImages.Png(32);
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
    public async Task A_browser_upload_keeps_its_file_name()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, User user) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        Guid citationId = await TestMedia.LoadCitationAsync(client, ct);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);

        HttpResponseMessage uploaded = await WebTestClient.SendBytesAsync(
            web, $"/api/citations/{citationId}/media?fileName=scan.png", TestImages.Png(), "image/png", true, ct);
        Assert.Equal(HttpStatusCode.OK, uploaded.StatusCode);
        Guid mediaId = (await uploaded.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("id").GetGuid();

        await using AsyncServiceScope scope = factory.Services.CreateAsyncScope();
        KapwaDbContext db = scope.ServiceProvider.GetRequiredService<KapwaDbContext>();
        CitationImage row = await db.CitationImages.IgnoreQueryFilters().SingleAsync(m => m.Id == mediaId, ct);
        Assert.Equal("scan.png", row.OriginalFileName);
        Assert.Equal("scan.png", row.Name);
        Assert.Equal(citationId, row.CitationId);
        Assert.NotNull(row.CitationHoldingId);
    }

    [Fact]
    public async Task A_browser_upload_to_a_citation_with_no_copies_is_kept_on_the_citation()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, User user) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);
        Guid citationId = (await McpTestClient.CallOkAsync(
            client,
            "add_citation",
            """
            {
              "source": {"title": "Register No Copies"},
              "citation": {"locator": "no. 1"},
              "names": [{"ref": "a"}]
            }
            """,
            ct)).GetProperty("citationId").GetGuid();

        HttpResponseMessage uploaded = await WebTestClient.SendBytesAsync(web, $"/api/citations/{citationId}/media", TestImages.Png(), "image/png", true, ct);
        Assert.Equal(HttpStatusCode.OK, uploaded.StatusCode);
        Guid mediaId = (await uploaded.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("id").GetGuid();

        JsonElement after = await WebTestClient.GetOkAsync(web, $"/api/citations/{citationId}", ct);
        JsonElement image = Assert.Single(after.GetProperty("media").EnumerateArray());
        Assert.Equal(mediaId, image.GetProperty("mediaId").GetGuid());
        Assert.Null(TestMedia.CopyOf(image));
    }

    [Fact]
    public async Task An_image_is_uploaded_to_the_copy_named_by_its_id_when_the_citation_has_several()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, User user) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);
        Guid citationId = (await McpTestClient.CallOkAsync(
            client,
            "add_citation",
            """
            {
              "source": {"title": "Register Two Copies"},
              "citation": {"locator": "no. 1", "repositories": [{"repositoryName": "Archive A"}, {"repositoryName": "Parish B"}]},
              "names": [{"ref": "a"}]
            }
            """,
            ct)).GetProperty("citationId").GetGuid();
        JsonElement before = await WebTestClient.GetOkAsync(web, $"/api/citations/{citationId}", ct);
        Guid parish = before.GetProperty("repositories").EnumerateArray()
            .Single(r => r.GetProperty("untrusted").GetProperty("repositoryName").GetString() == "Parish B").GetProperty("id").GetGuid();

        HttpResponseMessage unnamed = await WebTestClient.SendBytesAsync(web, $"/api/citations/{citationId}/media", TestImages.Png(), "image/png", true, ct);
        Assert.Equal(HttpStatusCode.OK, unnamed.StatusCode);

        HttpResponseMessage named = await WebTestClient.SendBytesAsync(web, $"/api/citations/{citationId}/media?citationHoldingId={parish}", TestImages.Png(40), "image/png", true, ct);
        Assert.Equal(HttpStatusCode.OK, named.StatusCode);
        Guid namedId = (await named.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("id").GetGuid();
        JsonElement after = await WebTestClient.GetOkAsync(web, $"/api/citations/{citationId}", ct);
        JsonElement[] images = after.GetProperty("media").EnumerateArray().ToArray();
        Assert.Equal(2, images.Length);
        Assert.Equal(parish, images.Single(m => m.GetProperty("mediaId").GetGuid() == namedId).GetProperty("citationHoldingId").GetGuid());
        Assert.Single(images, m => TestMedia.CopyOf(m) is null);
    }

    [Fact]
    public async Task A_source_takes_a_file_of_any_type_and_refuses_one_over_the_cap_or_one_that_is_empty_or_unsigned()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString) { MaxHoldingFileBytes = 1000 };
        (_, User user) = await TestTokens.MintAsync(factory);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);
        (Guid sourceId, Guid[] holdings) = await CreateSourceAsync(web, ["Archive A"], ct);
        Guid holdingId = holdings[0];

        Task<HttpResponseMessage> UploadAsync(Guid holding, byte[] bytes, string query = "", bool withToken = true) =>
            WebTestClient.SendBytesAsync(web, $"/api/sources/{sourceId}/files?holdingId={holding}{query.Replace('?', '&')}", bytes, "application/octet-stream", withToken, ct);

        byte[] pdf = [.. "%PDF-"u8.ToArray(), .. Enumerable.Repeat((byte)'x', 595)];
        HttpResponseMessage first = await UploadAsync(holdingId, pdf, "?fileName=register.pdf");
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        JsonElement created = await first.Content.ReadFromJsonAsync<JsonElement>(ct);
        Assert.True(created.GetProperty("created").GetBoolean());
        Guid mediaId = created.GetProperty("id").GetGuid();

        await using (AsyncServiceScope scope = factory.Services.CreateAsyncScope())
        {
            KapwaDbContext db = scope.ServiceProvider.GetRequiredService<KapwaDbContext>();
            MediaItem row = await db.Media.IgnoreQueryFilters().SingleAsync(ct);
            Assert.Equal(mediaId, row.Id);
            Assert.Equal(sourceId, row.SourceId);
            Assert.Equal([holdingId], await db.SourceFileHoldings.Where(l => l.MediaId == mediaId).Select(l => l.HoldingId).ToArrayAsync(ct));
            Assert.Equal("application/pdf", row.ContentType);
            Assert.Equal(600, row.ByteSize);
            Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(pdf)), row.Sha256);
            Assert.Equal("register.pdf", row.OriginalFileName);
        }

        int filesBefore = StoredFileCount(factory);
        JsonElement again = await (await UploadAsync(holdingId, pdf, "?fileName=other.pdf")).Content.ReadFromJsonAsync<JsonElement>(ct);
        Assert.False(again.GetProperty("created").GetBoolean());
        Assert.Equal(mediaId, again.GetProperty("id").GetGuid());
        Assert.Equal(filesBefore, StoredFileCount(factory));

        await AssertRejectedAsync(await UploadAsync(holdingId, new byte[1001]), "media_too_large");
        await AssertRejectedAsync(await UploadAsync(holdingId, []), "invalid_media");
        await AssertRejectedAsync(await UploadAsync(holdingId, "hello"u8.ToArray(), "?fileName=" + new string('n', 513)), "invalid_text");
        await AssertRejectedAsync(await UploadAsync(holdingId, "x"u8.ToArray(), withToken: false), "antiforgery_failed");
        Assert.Equal(filesBefore, StoredFileCount(factory));

        byte[] hello = [.. "hello"u8.ToArray(), .. Enumerable.Repeat((byte)'.', 295)];
        Assert.Equal(HttpStatusCode.OK, (await UploadAsync(holdingId, hello, "?fileName=%20%20")).StatusCode);

        await using (AsyncServiceScope scope = factory.Services.CreateAsyncScope())
        {
            KapwaDbContext db = scope.ServiceProvider.GetRequiredService<KapwaDbContext>();
            List<MediaItem> rows = await db.Media.IgnoreQueryFilters().ToListAsync(ct);
            Assert.Equal(2, rows.Count);
            MediaItem plain = rows.Single(r => r.Id != mediaId);
            Assert.Equal("application/octet-stream", plain.ContentType);
            Assert.Null(plain.OriginalFileName);
            Assert.Null(plain.Name);
        }

        HttpResponseMessage unknown = await UploadAsync(Guid.NewGuid(), pdf);
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        Assert.Equal("record_not_found", (await unknown.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString());

        HttpResponseMessage removed = await WebTestClient.SendJsonAsync(web, HttpMethod.Put, $"/api/sources/{sourceId}", new { title = "Register", holdings = Array.Empty<object>() }, ct);
        Assert.Equal(HttpStatusCode.NoContent, removed.StatusCode);
        HttpResponseMessage gone = await UploadAsync(holdingId, "abc"u8.ToArray());
        Assert.Equal(HttpStatusCode.NotFound, gone.StatusCode);
        Assert.Equal("record_not_found", (await gone.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString());

        async Task AssertRejectedAsync(HttpResponseMessage response, string code)
        {
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Equal(code, (await response.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString());
        }
    }

    [Fact]
    public async Task A_source_keeps_a_file_once_and_lists_each_holding_its_bytes_arrive_from()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString) { MaxHoldingFileBytes = 1000 };
        (_, User user) = await TestTokens.MintAsync(factory);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);
        (Guid sourceId, Guid[] holdings) = await CreateSourceAsync(web, ["Archive A", "Parish B"], ct);
        (_, Guid[] otherHoldings) = await CreateSourceAsync(web, ["Archive C"], ct);

        Task<HttpResponseMessage> UploadAsync(Guid source, Guid? holding, byte[] bytes, string? fileName = null)
        {
            List<string> query = [];
            if (holding is { } holdingId)
            {
                query.Add($"holdingId={holdingId}");
            }

            if (fileName is not null)
            {
                query.Add($"fileName={Uri.EscapeDataString(fileName)}");
            }

            return WebTestClient.SendBytesAsync(
                web, $"/api/sources/{source}/files" + (query.Count == 0 ? "" : "?" + string.Join('&', query)), bytes, "application/octet-stream", true, ct);
        }

        async Task<Guid[]> ListedAsync(Guid mediaId)
        {
            await using AsyncServiceScope scope = factory.Services.CreateAsyncScope();
            KapwaDbContext db = scope.ServiceProvider.GetRequiredService<KapwaDbContext>();
            return await db.SourceFileHoldings.Where(l => l.MediaId == mediaId).OrderBy(l => l.CreatedAt).ThenBy(l => l.Id).Select(l => l.HoldingId).ToArrayAsync(ct);
        }

        async Task<int> AuditCountAsync()
        {
            await using AsyncServiceScope scope = factory.Services.CreateAsyncScope();
            KapwaDbContext db = scope.ServiceProvider.GetRequiredService<KapwaDbContext>();
            return await db.AuditEntries.CountAsync(ct);
        }

        byte[] pdf = [.. "%PDF-"u8.ToArray(), .. Enumerable.Repeat((byte)'x', 95)];
        HttpResponseMessage first = await UploadAsync(sourceId, null, pdf, "register.pdf");
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        JsonElement created = await first.Content.ReadFromJsonAsync<JsonElement>(ct);
        Assert.True(created.GetProperty("created").GetBoolean());
        Guid mediaId = created.GetProperty("id").GetGuid();
        Assert.Empty(await ListedAsync(mediaId));

        await using (AsyncServiceScope scope = factory.Services.CreateAsyncScope())
        {
            KapwaDbContext db = scope.ServiceProvider.GetRequiredService<KapwaDbContext>();
            MediaItem row = await db.Media.SingleAsync(ct);
            Assert.Equal(sourceId, row.SourceId);
            Assert.Equal("application/pdf", row.ContentType);
        }

        int filesBefore = StoredFileCount(factory);
        JsonElement again = await (await UploadAsync(sourceId, holdings[0], pdf)).Content.ReadFromJsonAsync<JsonElement>(ct);
        Assert.False(again.GetProperty("created").GetBoolean());
        Assert.Equal(mediaId, again.GetProperty("id").GetGuid());
        Assert.Equal([holdings[0]], await ListedAsync(mediaId));

        JsonElement twice = await (await UploadAsync(sourceId, holdings[1], pdf)).Content.ReadFromJsonAsync<JsonElement>(ct);
        Assert.False(twice.GetProperty("created").GetBoolean());
        Assert.Equal(mediaId, twice.GetProperty("id").GetGuid());
        Assert.Equal([holdings[0], holdings[1]], await ListedAsync(mediaId));

        int audited = await AuditCountAsync();
        JsonElement third = await (await UploadAsync(sourceId, holdings[0], pdf)).Content.ReadFromJsonAsync<JsonElement>(ct);
        Assert.False(third.GetProperty("created").GetBoolean());
        Assert.Equal([holdings[0], holdings[1]], await ListedAsync(mediaId));
        Assert.Equal(audited, await AuditCountAsync());
        Assert.Equal(filesBefore, StoredFileCount(factory));

        byte[] other = [.. "%PDF-"u8.ToArray(), .. Enumerable.Repeat((byte)'y', 95)];
        HttpResponseMessage foreign = await UploadAsync(sourceId, otherHoldings[0], other);
        Assert.Equal(HttpStatusCode.NotFound, foreign.StatusCode);
        Assert.Equal("record_not_found", (await foreign.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString());
        HttpResponseMessage unknown = await UploadAsync(Guid.NewGuid(), null, other);
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        Assert.Equal("record_not_found", (await unknown.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString());

        HttpResponseMessage tooLarge = await UploadAsync(sourceId, null, new byte[1001]);
        Assert.Equal(HttpStatusCode.BadRequest, tooLarge.StatusCode);
        Assert.Equal("media_too_large", (await tooLarge.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString());

        await using (AsyncServiceScope scope = factory.Services.CreateAsyncScope())
        {
            KapwaDbContext db = scope.ServiceProvider.GetRequiredService<KapwaDbContext>();
            Assert.Equal(1, await db.Media.IgnoreQueryFilters().CountAsync(ct));
        }
    }

    [Fact]
    public async Task A_holding_file_downloads_under_its_name_and_an_image_still_shows_inline()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User user) = await TestTokens.MintAsync(factory);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);
        (Guid sourceId, Guid[] holdings) = await CreateSourceAsync(web, ["Archive A"], ct);

        async Task<Guid> UploadAsync(byte[] bytes, string? fileName)
        {
            HttpResponseMessage response = await WebTestClient.SendBytesAsync(
                web, $"/api/sources/{sourceId}/files?holdingId={holdings[0]}" + (fileName is null ? "" : $"&fileName={Uri.EscapeDataString(fileName)}"), bytes, "application/octet-stream", true, ct);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            return (await response.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("id").GetGuid();
        }

        byte[] pdf = "%PDF-1.7 register"u8.ToArray();
        Guid pdfId = await UploadAsync(pdf, "register 1914.pdf");
        HttpResponseMessage served = await web.GetAsync($"/api/media/{pdfId}", ct);
        Assert.Equal(HttpStatusCode.OK, served.StatusCode);
        Assert.Equal(pdf, await served.Content.ReadAsByteArrayAsync(ct));
        Assert.Equal("application/pdf", served.Content.Headers.ContentType?.MediaType);
        Assert.Equal("attachment", served.Content.Headers.ContentDisposition?.DispositionType);
        Assert.Equal("register 1914.pdf", served.Content.Headers.ContentDisposition?.FileNameStar);
        Assert.Equal("nosniff", Assert.Single(served.Headers.GetValues("X-Content-Type-Options")));
        Assert.Equal("default-src 'none'; sandbox allow-downloads", Assert.Single(served.Headers.GetValues("Content-Security-Policy")));
        Assert.Equal("bytes", Assert.Single(served.Headers.GetValues("Accept-Ranges")));

        using HttpRequestMessage ranged = new(HttpMethod.Get, $"/api/media/{pdfId}");
        ranged.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(0, 4);
        HttpResponseMessage partial = await web.SendAsync(ranged, ct);
        Assert.Equal(HttpStatusCode.PartialContent, partial.StatusCode);
        Assert.Equal("%PDF-", await partial.Content.ReadAsStringAsync(ct));

        // A renamed file downloads under its name, given back the original extension when the name dropped it.
        async Task<string?> DownloadNameAfterRenameAsync(string name)
        {
            (await WebTestClient.SendJsonAsync(web, HttpMethod.Put, $"/api/media/{pdfId}", new { name, holdingIds = new[] { holdings[0] } }, ct)).EnsureSuccessStatusCode();
            return (await web.GetAsync($"/api/media/{pdfId}", ct)).Content.Headers.ContentDisposition?.FileNameStar;
        }

        Assert.Equal("Burials 1914.pdf", await DownloadNameAfterRenameAsync("Burials 1914"));
        Assert.Equal("Burials 1914.PDF", await DownloadNameAfterRenameAsync("Burials 1914.PDF"));

        byte[] plain = "plain bytes"u8.ToArray();
        Guid plainId = await UploadAsync(plain, null);
        HttpResponseMessage unnamed = await web.GetAsync($"/api/media/{plainId}", ct);
        Assert.Equal("application/octet-stream", unnamed.Content.Headers.ContentType?.MediaType);
        Assert.Equal("attachment", unnamed.Content.Headers.ContentDisposition?.DispositionType);
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(plain)), unnamed.Content.Headers.ContentDisposition?.FileNameStar ?? unnamed.Content.Headers.ContentDisposition?.FileName);

        Guid pngId = await UploadAsync(TestImages.Png(), "scan.png");
        HttpResponseMessage image = await web.GetAsync($"/api/media/{pngId}", ct);
        Assert.Equal("image/png", image.Content.Headers.ContentType?.MediaType);
        Assert.Equal("inline", image.Content.Headers.ContentDisposition?.DispositionType);
        Assert.Equal("default-src 'none'", Assert.Single(image.Headers.GetValues("Content-Security-Policy")));
    }

    [Fact]
    public async Task Removing_a_file_hides_it_and_removing_it_again_is_not_found()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User user) = await TestTokens.MintAsync(factory);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);
        (Guid sourceId, Guid[] holdings) = await CreateSourceAsync(web, ["Archive A"], ct);
        HttpResponseMessage uploaded = await WebTestClient.SendBytesAsync(
            web, $"/api/sources/{sourceId}/files?holdingId={holdings[0]}&fileName=register.pdf", "%PDF-1.7"u8.ToArray(), "application/pdf", true, ct);
        Guid mediaId = (await uploaded.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("id").GetGuid();

        HttpResponseMessage removed = await WebTestClient.SendJsonAsync(web, HttpMethod.Delete, $"/api/media/{mediaId}", null, ct);
        Assert.Equal(HttpStatusCode.NoContent, removed.StatusCode);
        await AssertNotFoundAsync(web, $"/api/media/{mediaId}", ct);
        JsonElement page = await WebTestClient.GetOkAsync(web, $"/api/sources/{sourceId}", ct);
        Assert.Empty(page.GetProperty("files").EnumerateArray());

        await using (AsyncServiceScope scope = factory.Services.CreateAsyncScope())
        {
            KapwaDbContext db = scope.ServiceProvider.GetRequiredService<KapwaDbContext>();
            Assert.NotNull((await db.Media.IgnoreQueryFilters().SingleAsync(m => m.Id == mediaId, ct)).DeletedAt);
        }

        foreach (Guid id in new[] { mediaId, Guid.NewGuid() })
        {
            HttpResponseMessage again = await WebTestClient.SendJsonAsync(web, HttpMethod.Delete, $"/api/media/{id}", null, ct);
            Assert.Equal(HttpStatusCode.NotFound, again.StatusCode);
            Assert.Equal("record_not_found", (await again.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString());
        }
    }

    [Fact]
    public async Task A_citation_image_s_copy_is_set_changed_and_cleared_and_a_holding_file_takes_none()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, User user) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);

        async Task<(Guid CitationId, Guid[] Copies)> LoadAsync(string title, string repositories)
        {
            Guid id = (await McpTestClient.CallOkAsync(
                client,
                "add_citation",
                $$"""
                {
                  "source": {"title": "{{title}}"},
                  "citation": {"locator": "no. 1", "repositories": [{{repositories}}]},
                  "names": [{"ref": "a"}]
                }
                """,
                ct)).GetProperty("citationId").GetGuid();
            JsonElement read = await WebTestClient.GetOkAsync(web, $"/api/citations/{id}", ct);
            return (id, read.GetProperty("repositories").EnumerateArray().Select(r => r.GetProperty("id").GetGuid()).ToArray());
        }

        (Guid citationId, Guid[] copies) = await LoadAsync("Register Two", """{"repositoryName": "Archive A"}, {"repositoryName": "Parish B"}""");
        (_, Guid[] otherCopies) = await LoadAsync("Register Other", """{"repositoryName": "Archive C"}""");
        HttpResponseMessage uploaded = await WebTestClient.SendBytesAsync(web, $"/api/citations/{citationId}/media", TestImages.Png(), "image/png", true, ct);
        Guid mediaId = (await uploaded.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("id").GetGuid();

        async Task<Guid?> CopyAsync()
        {
            JsonElement read = await WebTestClient.GetOkAsync(web, $"/api/citations/{citationId}", ct);
            JsonElement image = read.GetProperty("media").EnumerateArray().Single(m => m.GetProperty("mediaId").GetGuid() == mediaId);
            return TestMedia.CopyOf(image);
        }

        Task<HttpResponseMessage> PutAsync(Guid id, Guid? copy) =>
            WebTestClient.SendJsonAsync(web, HttpMethod.Put, $"/api/media/{id}", new { name = (string?)null, citationHoldingId = copy }, ct);

        Assert.Null(await CopyAsync());
        Assert.Equal(HttpStatusCode.NoContent, (await PutAsync(mediaId, copies[0])).StatusCode);
        Assert.Equal(copies[0], await CopyAsync());
        Assert.Equal(HttpStatusCode.NoContent, (await PutAsync(mediaId, copies[1])).StatusCode);
        Assert.Equal(copies[1], await CopyAsync());

        HttpResponseMessage foreign = await PutAsync(mediaId, otherCopies[0]);
        Assert.Equal(HttpStatusCode.NotFound, foreign.StatusCode);
        Assert.Equal("record_not_found", (await foreign.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString());
        Assert.Equal(copies[1], await CopyAsync());

        Assert.Equal(HttpStatusCode.NoContent, (await PutAsync(mediaId, null)).StatusCode);
        Assert.Null(await CopyAsync());

        (Guid sourceId, Guid[] holdings) = await CreateSourceAsync(web, ["Archive A"], ct);
        HttpResponseMessage file = await WebTestClient.SendBytesAsync(
            web, $"/api/sources/{sourceId}/files?holdingId={holdings[0]}&fileName=index.txt&name=kept", "burials"u8.ToArray(), "text/plain", true, ct);
        Guid fileId = (await file.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("id").GetGuid();
        HttpResponseMessage refused = await WebTestClient.SendJsonAsync(
            web, HttpMethod.Put, $"/api/media/{fileId}", new { name = "changed", citationHoldingId = copies[0] }, ct);
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Equal("invalid_value", (await refused.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString());
        JsonElement page = await WebTestClient.GetOkAsync(web, $"/api/sources/{sourceId}", ct);
        JsonElement stored = page.GetProperty("files")[0];
        Assert.Equal("kept", stored.GetProperty("untrusted").GetProperty("name").GetString());
    }

    [Fact]
    public async Task A_citation_image_is_kept_apart_from_the_source_s_files_and_still_served_changed_and_removed_by_its_id()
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
        Guid copyId = citation.GetProperty("repositories")[0].GetProperty("id").GetGuid();
        Guid holdingId = (await WebTestClient.GetOkAsync(web, $"/api/sources/{sourceId}", ct)).GetProperty("holdings")[0].GetProperty("id").GetGuid();

        byte[] png = TestImages.Png();
        HttpResponseMessage uploaded = await WebTestClient.SendBytesAsync(web, $"/api/citations/{citationId}/media?fileName=baptism.png", png, "image/png", true, ct);
        Assert.Equal(HttpStatusCode.OK, uploaded.StatusCode);
        Guid imageId = (await uploaded.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("id").GetGuid();
        Guid fileId = await TestMedia.UploadToSourceAsync(web, sourceId, holdingId, png, "baptism.png", ct);
        Assert.NotEqual(imageId, fileId);

        async Task<Guid[]> FilesOfSourceAsync() =>
            (await WebTestClient.GetOkAsync(web, $"/api/sources/{sourceId}", ct)).GetProperty("files").EnumerateArray().Select(f => f.GetProperty("mediaId").GetGuid()).ToArray();
        async Task<Guid[]> IdsAsync(string url) =>
            (await WebTestClient.GetOkAsync(web, url, ct)).GetProperty("results").EnumerateArray().Select(h => h.GetProperty("id").GetGuid()).ToArray();

        Assert.Equal([fileId], await FilesOfSourceAsync());
        Assert.Equal([fileId], await IdsAsync("/api/files/list"));
        Assert.Equal([fileId], await IdsAsync("/api/search?kind=file&q=baptism"));

        JsonElement read = await WebTestClient.GetOkAsync(web, $"/api/citations/{citationId}", ct);
        Assert.Equal([imageId], read.GetProperty("media").EnumerateArray().Select(m => m.GetProperty("mediaId").GetGuid()).ToArray());

        HttpResponseMessage served = await web.GetAsync($"/api/media/{imageId}", ct);
        Assert.Equal(HttpStatusCode.OK, served.StatusCode);
        Assert.Equal(png, await served.Content.ReadAsByteArrayAsync(ct));
        Assert.Equal("inline", served.Content.Headers.ContentDisposition?.DispositionType);

        Assert.Equal(
            HttpStatusCode.NoContent,
            (await WebTestClient.SendJsonAsync(web, HttpMethod.Put, $"/api/media/{imageId}", new { name = "front", citationHoldingId = copyId }, ct)).StatusCode);
        JsonElement changed = (await WebTestClient.GetOkAsync(web, $"/api/citations/{citationId}", ct)).GetProperty("media")[0];
        Assert.Equal("front", changed.GetProperty("untrusted").GetProperty("name").GetString());
        Assert.Equal("baptism.png", changed.GetProperty("untrusted").GetProperty("originalFileName").GetString());
        Assert.Equal(copyId, TestMedia.CopyOf(changed));

        HttpResponseMessage refused = await WebTestClient.SendJsonAsync(
            web, HttpMethod.Put, $"/api/media/{imageId}", new { name = "front", holdingIds = new[] { holdingId } }, ct);
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Equal("invalid_value", (await refused.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString());
        HttpResponseMessage withNotes = await WebTestClient.SendJsonAsync(
            web, HttpMethod.Put, $"/api/media/{imageId}", new { name = "front", notes = "Torn at the edge", citationHoldingId = copyId }, ct);
        Assert.Equal(HttpStatusCode.BadRequest, withNotes.StatusCode);
        Assert.Equal("invalid_value", (await withNotes.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString());
        Assert.Empty(await IdsAsync("/api/search?kind=file&q=front"));

        Assert.Equal(HttpStatusCode.NoContent, (await WebTestClient.SendJsonAsync(web, HttpMethod.Delete, $"/api/media/{imageId}", null, ct)).StatusCode);
        await AssertNotFoundAsync(web, $"/api/media/{imageId}", ct);
        Assert.Empty((await WebTestClient.GetOkAsync(web, $"/api/citations/{citationId}", ct)).GetProperty("media").EnumerateArray());
        Assert.Equal([fileId], await FilesOfSourceAsync());
        Assert.Equal(HttpStatusCode.OK, (await web.GetAsync($"/api/media/{fileId}", ct)).StatusCode);
    }

    [Fact]
    public async Task A_source_file_s_holdings_are_set_changed_and_cleared_and_a_holding_of_another_source_is_refused()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, User user) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);
        (Guid sourceId, Guid[] holdings) = await CreateSourceAsync(web, ["Archive A", "Parish B"], ct);
        (_, Guid[] otherHoldings) = await CreateSourceAsync(web, ["Archive C"], ct);
        Guid fileId = await TestMedia.UploadToSourceAsync(web, sourceId, holdings[0], "burials"u8.ToArray(), "index.txt", ct, name: "kept");

        async Task<Guid[]> HoldingsAsync()
        {
            JsonElement read = await McpTestClient.CallOkAsync(client, "get_media", JsonSerializer.Serialize(new { mediaId = fileId }), ct);
            Assert.Equal(sourceId, read.GetProperty("sourceId").GetGuid());
            return read.GetProperty("holdingIds").EnumerateArray().Select(h => h.GetGuid()).ToArray();
        }

        Task<HttpResponseMessage> PutAsync(object body) => WebTestClient.SendJsonAsync(web, HttpMethod.Put, $"/api/media/{fileId}", body, ct);

        Assert.Equal([holdings[0]], await HoldingsAsync());
        Assert.Equal(HttpStatusCode.NoContent, (await PutAsync(new { name = "changed", holdingIds = new[] { holdings[1], holdings[0] } })).StatusCode);
        Assert.Equal(holdings.Order(), (await HoldingsAsync()).Order());

        Assert.Equal(HttpStatusCode.NoContent, (await PutAsync(new { name = "changed", holdingIds = new[] { holdings[1] } })).StatusCode);
        Assert.Equal([holdings[1]], await HoldingsAsync());

        HttpResponseMessage foreign = await PutAsync(new { name = "other", holdingIds = new[] { holdings[1], otherHoldings[0] } });
        Assert.Equal(HttpStatusCode.NotFound, foreign.StatusCode);
        Assert.Equal("record_not_found", (await foreign.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString());
        Assert.Equal([holdings[1]], await HoldingsAsync());

        HttpResponseMessage copy = await PutAsync(new { name = "other", holdingIds = new[] { holdings[1] }, citationHoldingId = Guid.NewGuid() });
        Assert.Equal(HttpStatusCode.BadRequest, copy.StatusCode);
        Assert.Equal("invalid_value", (await copy.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString());

        Assert.Equal(HttpStatusCode.NoContent, (await PutAsync(new { name = "changed", holdingIds = Array.Empty<Guid>() })).StatusCode);
        Assert.Empty(await HoldingsAsync());

        // A missing list is an empty list.
        Assert.Equal(HttpStatusCode.NoContent, (await PutAsync(new { name = "changed", holdingIds = new[] { holdings[0] } })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await PutAsync(new { name = "last" })).StatusCode);
        Assert.Empty(await HoldingsAsync());

        await using AsyncServiceScope scope = factory.Services.CreateAsyncScope();
        KapwaDbContext db = scope.ServiceProvider.GetRequiredService<KapwaDbContext>();
        Assert.Equal("last", (await db.Media.SingleAsync(m => m.Id == fileId, ct)).Name);
    }

    [Fact]
    public async Task A_file_is_renamed_back_to_its_original_file_name_given_notes_and_searched_as_renamed()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User user) = await TestTokens.MintAsync(factory);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);
        (Guid sourceId, Guid[] holdings) = await CreateSourceAsync(web, ["Archive A"], ct);
        HttpResponseMessage uploaded = await WebTestClient.SendBytesAsync(
            web, $"/api/sources/{sourceId}/files?holdingId={holdings[0]}&fileName=index.txt&name=first%20draft", "burials"u8.ToArray(), "text/plain", true, ct);
        Guid mediaId = (await uploaded.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("id").GetGuid();
        Assert.Equal(("first draft", "index.txt", (string?)null), await StoredAsync());

        Task<HttpResponseMessage> PutAsync(Guid id, string? name, string? notes = null) =>
            WebTestClient.SendJsonAsync(web, HttpMethod.Put, $"/api/media/{id}", new { name, notes, holdingIds = new[] { holdings[0] } }, ct);

        Assert.Equal(HttpStatusCode.NoContent, (await PutAsync(mediaId, "  Burials 1920, ff. 1–60  ", "  Typed from the index card.\nTwo lines.  ")).StatusCode);
        Assert.Equal(("Burials 1920, ff. 1–60", "index.txt", "Typed from the index card.\nTwo lines."), await StoredAsync());
        Assert.Equal([mediaId], await FoundAsync("burials%201920"));
        Assert.Equal([mediaId], await FoundAsync("index.txt"));
        Assert.Empty(await FoundAsync("draft"));
        Assert.Empty(await FoundAsync("index%20card"));

        Assert.Equal(HttpStatusCode.NoContent, (await PutAsync(mediaId, "   ", "   ")).StatusCode);
        Assert.Equal(("index.txt", "index.txt", (string?)null), await StoredAsync());
        Assert.Empty(await FoundAsync("burials"));
        Assert.Equal([mediaId], await FoundAsync("index"));

        await using (AsyncServiceScope scope = factory.Services.CreateAsyncScope())
        {
            KapwaDbContext db = scope.ServiceProvider.GetRequiredService<KapwaDbContext>();
            List<AuditEntry> updates = await db.AuditEntries
                .Where(a => a.RecordType == "media" && a.RecordId == mediaId && a.OperationType == AuditOperationType.Update)
                .OrderBy(a => a.Timestamp)
                .ToListAsync(ct);
            Assert.Equal(2, updates.Count);
            Assert.Equal("first draft", JsonDocument.Parse(updates[0].Before!).RootElement.GetProperty("name").GetString());
            Assert.Equal("Burials 1920, ff. 1–60", JsonDocument.Parse(updates[0].After!).RootElement.GetProperty("name").GetString());
            Assert.Equal("Typed from the index card.\nTwo lines.", JsonDocument.Parse(updates[0].After!).RootElement.GetProperty("notes").GetString());
            Assert.Equal("index.txt", JsonDocument.Parse(updates[1].After!).RootElement.GetProperty("name").GetString());
            Assert.Equal(JsonValueKind.Null, JsonDocument.Parse(updates[1].After!).RootElement.GetProperty("notes").ValueKind);
        }

        HttpResponseMessage tooLong = await PutAsync(mediaId, new string('n', 513));
        Assert.Equal(HttpStatusCode.BadRequest, tooLong.StatusCode);
        Assert.Equal("invalid_text", (await tooLong.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString());

        HttpResponseMessage unsigned = await WebTestClient.SendAsync(web, HttpMethod.Put, $"/api/media/{mediaId}", JsonContent.Create(new { name = "x" }), withToken: false, ct);
        Assert.Equal(HttpStatusCode.BadRequest, unsigned.StatusCode);
        Assert.Equal("antiforgery_failed", (await unsigned.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString());

        Assert.Equal(HttpStatusCode.NoContent, (await WebTestClient.SendJsonAsync(web, HttpMethod.Delete, $"/api/media/{mediaId}", null, ct)).StatusCode);
        foreach (Guid id in new[] { mediaId, Guid.NewGuid() })
        {
            HttpResponseMessage missing = await PutAsync(id, "late");
            Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
            Assert.Equal("record_not_found", (await missing.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString());
        }

        async Task<(string? Name, string? OriginalFileName, string? Notes)> StoredAsync()
        {
            JsonElement page = await WebTestClient.GetOkAsync(web, $"/api/sources/{sourceId}", ct);
            JsonElement untrusted = page.GetProperty("files")[0].GetProperty("untrusted");
            string? Text(string property) =>
                untrusted.GetProperty(property) is { ValueKind: JsonValueKind.String } value ? value.GetString() : null;
            return (Text("name"), Text("originalFileName"), Text("notes"));
        }

        async Task<Guid[]> FoundAsync(string query) =>
            (await WebTestClient.GetOkAsync(web, $"/api/search?kind=file&q={query}", ct))
                .GetProperty("results").EnumerateArray().Select(h => h.GetProperty("id").GetGuid()).ToArray();
    }

    // Stored files, leaving out the temporary files of uploads in flight.
    internal static int StoredFileCount(KapwaApiFactory factory) =>
        Directory.Exists(factory.MediaPath)
            ? Directory.EnumerateFiles(factory.MediaPath, "*", SearchOption.AllDirectories)
                .Count(f => !f.Contains(Path.DirectorySeparatorChar + "incoming" + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            : 0;

    // A source with one holding for each repository name, and the holdings' IDs in the same order.
    internal static async Task<(Guid SourceId, Guid[] Holdings)> CreateSourceAsync(HttpClient web, string[] repositories, CancellationToken ct)
    {
        Guid sourceId = await WebTestClient.CreateAsync(
            web, "/api/sources", new { title = "Register", holdings = repositories.Select(r => new { repositoryName = r }).ToArray() }, ct);
        JsonElement page = await WebTestClient.GetOkAsync(web, $"/api/sources/{sourceId}", ct);
        return (sourceId, page.GetProperty("holdings").EnumerateArray().Select(h => h.GetProperty("id").GetGuid()).ToArray());
    }

    private static async Task AssertNotFoundAsync(HttpClient web, string url, CancellationToken ct)
    {
        HttpResponseMessage response = await web.GetAsync(url, ct);
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("media_not_found", (await response.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString());
    }
}
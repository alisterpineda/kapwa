using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;

using Kapwa.Api.Auth;
using Kapwa.Core;
using Kapwa.Core.Media;
using Kapwa.Core.Model;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using ModelContextProtocol;
using ModelContextProtocol.Client;

using Xunit;

namespace Kapwa.Tests.Integration.Mcp;

public class MediaUploadTests(PostgresFixture postgres)
{
    private static string Args(Guid citationId, string? name = null, string? fileName = null, string? repositoryName = null) =>
        JsonSerializer.Serialize(new { citationId, name, fileName, repositoryName });

    private static async Task<string> UploadUrlAsync(McpClient client, string arguments, CancellationToken ct) =>
        (await McpTestClient.CallOkAsync(client, "create_media_upload", arguments, ct)).GetProperty("uploadUrl").GetString()!;

    // Sends the bytes as a script does: the file is the request body, with no session cookie, no token and no antiforgery header.
    private static Task<HttpResponseMessage> SendAsync(HttpClient anyone, string uploadUrl, byte[] bytes, CancellationToken ct) =>
        anyone.PostAsync(uploadUrl, new ByteArrayContent(bytes), ct);

    private static async Task AssertRefusedAsync(HttpResponseMessage response, HttpStatusCode status, string code, CancellationToken ct)
    {
        Assert.Equal(status, response.StatusCode);
        Assert.Equal(code, (await response.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task An_upload_address_stores_one_image_as_the_user_who_asked_for_it_and_then_stops_working()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, User user) = await TestTokens.MintAsync(factory, "agent-a");
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);
        using HttpClient anyone = factory.CreateClient();
        Guid citationId = await TestMedia.LoadCitationAsync(client, ct);

        JsonElement ticket = await McpTestClient.CallOkAsync(
            client, "create_media_upload", Args(citationId, "folio 153", "004012345_00123.jpg"), ct);
        string uploadUrl = ticket.GetProperty("uploadUrl").GetString()!;
        Assert.StartsWith("http://localhost/api/media-uploads/", uploadUrl);
        Assert.Equal(MediaSniffer.MaxBytes, ticket.GetProperty("maxBytes").GetInt64());
        DateTimeOffset expiresAt = ticket.GetProperty("expiresAt").GetDateTimeOffset();
        Assert.InRange(expiresAt - DateTimeOffset.UtcNow, TimeSpan.FromMinutes(9), TimeSpan.FromMinutes(10));

        // Asking for the address writes nothing.
        Assert.Empty((await WebTestClient.GetOkAsync(web, $"/api/citations/{citationId}", ct)).GetProperty("media").EnumerateArray());

        byte[] png = TestImages.Png();
        HttpResponseMessage sent = await SendAsync(anyone, uploadUrl, png, ct);
        Assert.Equal(HttpStatusCode.OK, sent.StatusCode);
        JsonElement stored = await sent.Content.ReadFromJsonAsync<JsonElement>(ct);
        Assert.True(stored.GetProperty("created").GetBoolean());
        Assert.Equal(citationId, stored.GetProperty("citationId").GetGuid());
        Assert.Equal("image/png", stored.GetProperty("contentType").GetString());
        Assert.Equal(png.Length, stored.GetProperty("byteSize").GetInt64());
        string sha = stored.GetProperty("sha256").GetString()!;
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(png)), sha);
        Assert.Equal(png, await File.ReadAllBytesAsync(factory.StoredFilePath(sha), ct));
        Guid mediaId = stored.GetProperty("mediaId").GetGuid();

        JsonElement media = Assert.Single((await WebTestClient.GetOkAsync(web, $"/api/citations/{citationId}", ct)).GetProperty("media").EnumerateArray());
        Assert.Equal(mediaId, media.GetProperty("mediaId").GetGuid());
        Assert.Equal("folio 153", media.GetProperty("untrusted").GetProperty("name").GetString());
        Assert.Equal("004012345_00123.jpg", media.GetProperty("untrusted").GetProperty("originalFileName").GetString());
        Assert.NotNull(TestMedia.CopyOf(media));

        // The write is audited under the user and client that asked for the address.
        await using (AsyncServiceScope scope = factory.Services.CreateAsyncScope())
        {
            KapwaDbContext db = scope.ServiceProvider.GetRequiredService<KapwaDbContext>();
            AuditEntry audit = await db.AuditEntries.IgnoreQueryFilters().SingleAsync(a => a.RecordType == "citation_image", ct);
            Assert.Equal(stored.GetProperty("batchId").GetGuid(), audit.BatchId);
            Assert.Equal(mediaId, audit.RecordId);
            Assert.Equal(user.Id, audit.ActorUserId);
            Assert.Equal("agent-a", audit.ClientId);
        }

        // The address stored its image, so it takes no other, nor the same one again.
        await AssertRefusedAsync(await SendAsync(anyone, uploadUrl, TestImages.Png(40), ct), HttpStatusCode.NotFound, "upload_not_found", ct);
        await AssertRefusedAsync(await SendAsync(anyone, uploadUrl, png, ct), HttpStatusCode.NotFound, "upload_not_found", ct);

        // A new address sent the image the citation already holds leaves it as it is, and is used up all the same.
        string second = await UploadUrlAsync(client, Args(citationId), ct);
        JsonElement again = await (await SendAsync(anyone, second, png, ct)).Content.ReadFromJsonAsync<JsonElement>(ct);
        Assert.False(again.GetProperty("created").GetBoolean());
        Assert.Equal(mediaId, again.GetProperty("mediaId").GetGuid());
        Assert.Equal(JsonValueKind.Null, again.GetProperty("batchId").ValueKind);
        await AssertRefusedAsync(await SendAsync(anyone, second, png, ct), HttpStatusCode.NotFound, "upload_not_found", ct);
        Assert.Single((await WebTestClient.GetOkAsync(web, $"/api/citations/{citationId}", ct)).GetProperty("media").EnumerateArray());

        // An address nobody was given.
        await AssertRefusedAsync(
            await SendAsync(anyone, "http://localhost/api/media-uploads/" + new string('0', 64), png, ct), HttpStatusCode.NotFound, "upload_not_found", ct);
    }

    [Fact]
    public async Task A_refused_upload_stores_nothing_and_leaves_its_address_working()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        using HttpClient anyone = factory.CreateClient();
        Guid citationId = await TestMedia.LoadCitationAsync(client, ct);
        string uploadUrl = await UploadUrlAsync(client, Args(citationId), ct);

        async Task<int> RowsAsync()
        {
            await using AsyncServiceScope scope = factory.Services.CreateAsyncScope();
            return await scope.ServiceProvider.GetRequiredService<KapwaDbContext>().CitationImages.IgnoreQueryFilters().CountAsync(ct);
        }

        async Task RefusedAsync(byte[] bytes, string code)
        {
            await AssertRefusedAsync(await SendAsync(anyone, uploadUrl, bytes, ct), HttpStatusCode.BadRequest, code, ct);
            Assert.Equal(0, await RowsAsync());
        }

        // The type is decided by the bytes, whatever the request calls them.
        await RefusedAsync("<svg xmlns=\"http://www.w3.org/2000/svg\"/>"u8.ToArray(), "unsupported_media_type");
        await RefusedAsync("<!doctype html><html></html>"u8.ToArray(), "unsupported_media_type");
        await RefusedAsync([.. "RIFF"u8, 0, 0, 0, 0, .. "WAVE"u8, 0, 0], "unsupported_media_type");
        await RefusedAsync([], "invalid_media");
        await RefusedAsync(TestImages.Png((int)MediaSniffer.MaxBytes + 1 - TestImages.PngSignature.Length), "media_too_large");

        // A form, as curl -F sends, is not the file itself.
        using MultipartFormDataContent form = new() { { new ByteArrayContent(TestImages.Png()), "file", "page.png" } };
        await AssertRefusedAsync(await anyone.PostAsync(uploadUrl, form, ct), HttpStatusCode.BadRequest, "invalid_media", ct);
        Assert.Equal(0, await RowsAsync());

        // The same address still takes the largest image that is accepted, called a URL-encoded form as curl --data-binary calls it.
        using ByteArrayContent largest = new(TestImages.Png((int)MediaSniffer.MaxBytes - TestImages.PngSignature.Length));
        largest.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/x-www-form-urlencoded");
        HttpResponseMessage sent = await anyone.PostAsync(uploadUrl, largest, ct);
        Assert.Equal(HttpStatusCode.OK, sent.StatusCode);
        Assert.Equal(MediaSniffer.MaxBytes, (await sent.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("byteSize").GetInt64());
        Assert.Equal(1, await RowsAsync());
    }

    [Fact]
    public async Task An_upload_names_the_copy_at_the_repository_given_and_an_unknown_one_is_refused_before_any_address_is_given()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, User user) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);
        using HttpClient anyone = factory.CreateClient();

        Guid citationId = (await McpTestClient.CallOkAsync(
            client,
            "add_citation",
            """
            {
              "source": {"title": "Register TWO"},
              "citation": {"locator": "no. 1", "repositories": [
                {"repositoryName": "Archive A", "url": "https://a.example/2"}, {"repositoryName": "Parish B", "url": "https://b.example/2"}]},
              "names": [{"ref": "a"}]
            }
            """,
            ct)).GetProperty("citationId").GetGuid();

        await McpTestClient.AssertRefusedAsync(client, "create_media_upload", Args(citationId, repositoryName: "Nowhere"), "record_not_found", ct);
        await McpTestClient.AssertRefusedAsync(client, "create_media_upload", Args(Guid.NewGuid()), "record_not_found", ct);
        await McpTestClient.AssertRefusedAsync(client, "create_media_upload", Args(citationId, name: new string('n', 5000)), "invalid_text", ct);

        async Task<JsonElement> StoredAsync(string arguments, byte[] bytes)
        {
            HttpResponseMessage sent = await SendAsync(anyone, await UploadUrlAsync(client, arguments, ct), bytes, ct);
            Assert.Equal(HttpStatusCode.OK, sent.StatusCode);
            Guid mediaId = (await sent.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("mediaId").GetGuid();
            return (await WebTestClient.GetOkAsync(web, $"/api/citations/{citationId}", ct)).GetProperty("media").EnumerateArray()
                .Single(m => m.GetProperty("mediaId").GetGuid() == mediaId);
        }

        JsonElement citation = await WebTestClient.GetOkAsync(web, $"/api/citations/{citationId}", ct);
        Guid parish = citation.GetProperty("repositories").EnumerateArray()
            .Single(r => r.GetProperty("untrusted").GetProperty("repositoryName").GetString() == "Parish B")
            .GetProperty("id").GetGuid();

        Assert.Equal(parish, TestMedia.CopyOf(await StoredAsync(Args(citationId, repositoryName: "Parish B"), TestImages.Png(40))));

        // With two copies and no repository named, the image names none.
        Assert.Null(TestMedia.CopyOf(await StoredAsync(Args(citationId), TestImages.Png(41))));
    }

    [Fact]
    public async Task An_upload_address_stops_working_ten_minutes_after_it_is_given()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        TestClock clock = new();
        await using KapwaApiFactory factory = new(connectionString) { Clock = clock };
        (string token, _) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        using HttpClient anyone = factory.CreateClient();
        Guid citationId = await TestMedia.LoadCitationAsync(client, ct);

        DateTimeOffset asked = clock.UtcNow;
        JsonElement ticket = await McpTestClient.CallOkAsync(client, "create_media_upload", Args(citationId), ct);
        string late = ticket.GetProperty("uploadUrl").GetString()!;
        Assert.Equal(asked + MediaUploadTickets.Lifetime, ticket.GetProperty("expiresAt").GetDateTimeOffset());
        string inTime = await UploadUrlAsync(client, Args(citationId), ct);

        clock.UtcNow = asked + MediaUploadTickets.Lifetime - TimeSpan.FromSeconds(1);
        Assert.Equal(HttpStatusCode.OK, (await SendAsync(anyone, inTime, TestImages.Png(), ct)).StatusCode);

        clock.UtcNow = asked + MediaUploadTickets.Lifetime;
        await AssertRefusedAsync(await SendAsync(anyone, late, TestImages.Png(40), ct), HttpStatusCode.NotFound, "upload_not_found", ct);

        // Setting the clock back does not bring it back.
        clock.UtcNow = asked;
        await AssertRefusedAsync(await SendAsync(anyone, late, TestImages.Png(40), ct), HttpStatusCode.NotFound, "upload_not_found", ct);
    }

    [Fact]
    public async Task Only_a_writer_gets_an_upload_address_and_it_stops_working_when_they_may_no_longer_write()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);

        // An admin first, so no token check below makes its user admin.
        await TestTokens.MintAsync(factory, role: UserRole.Admin);
        (string editorToken, User editor) = await TestTokens.MintAsync(factory, role: UserRole.Editor);
        (string viewerToken, _) = await TestTokens.MintAsync(factory, role: UserRole.Viewer);
        await using McpClient editorClient = await McpTestClient.ConnectAsync(factory, editorToken);
        await using McpClient viewerClient = await McpTestClient.ConnectAsync(factory, viewerToken);
        using HttpClient anyone = factory.CreateClient();
        Guid citationId = await TestMedia.LoadCitationAsync(editorClient, ct);

        await Assert.ThrowsAnyAsync<McpException>(() => McpTestClient.CallJsonAsync(viewerClient, "create_media_upload", Args(citationId), ct));

        // The address needs no sign-in, and a signed-in browser needs no antiforgery token for it.
        using HttpClient web = await WebTestClient.SignedInAsync(factory, editor.Id);
        string first = await UploadUrlAsync(editorClient, Args(citationId), ct);
        Assert.Equal(HttpStatusCode.OK, (await SendAsync(web, first, TestImages.Png(), ct)).StatusCode);

        // Without an address, the citation's own upload route still wants a session.
        Assert.Equal(HttpStatusCode.Unauthorized, (await SendAsync(anyone, $"/api/citations/{citationId}/media", TestImages.Png(40), ct)).StatusCode);

        string held = await UploadUrlAsync(editorClient, Args(citationId), ct);
        await using (AsyncServiceScope scope = factory.Services.CreateAsyncScope())
        {
            KapwaDbContext db = scope.ServiceProvider.GetRequiredService<KapwaDbContext>();
            await db.Users.Where(u => u.Id == editor.Id).ExecuteUpdateAsync(s => s.SetProperty(u => u.Role, UserRole.Viewer), ct);
        }

        await AssertRefusedAsync(await SendAsync(anyone, held, TestImages.Png(40), ct), HttpStatusCode.Forbidden, "forbidden", ct);
        await AssertRefusedAsync(await SendAsync(anyone, held, TestImages.Png(40), ct), HttpStatusCode.NotFound, "upload_not_found", ct);
    }

    [Fact]
    public async Task A_script_on_another_site_may_send_to_an_upload_address_and_to_nothing_else()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        using HttpClient anyone = factory.CreateClient();
        Guid citationId = await TestMedia.LoadCitationAsync(client, ct);
        string uploadUrl = await UploadUrlAsync(client, Args(citationId), ct);

        static HttpRequestMessage Preflight(string url)
        {
            HttpRequestMessage request = new(HttpMethod.Options, url);
            request.Headers.Add("Origin", "https://records.example");
            request.Headers.Add("Access-Control-Request-Method", "POST");
            request.Headers.Add("Access-Control-Request-Headers", "content-type");
            return request;
        }

        using HttpRequestMessage preflight = Preflight(uploadUrl);
        HttpResponseMessage allowed = await anyone.SendAsync(preflight, ct);
        Assert.Equal(HttpStatusCode.NoContent, allowed.StatusCode);
        Assert.Equal("*", Assert.Single(allowed.Headers.GetValues("Access-Control-Allow-Origin")));

        // The preflight stores nothing and uses nothing up.
        using HttpRequestMessage send = new(HttpMethod.Post, uploadUrl) { Content = new ByteArrayContent(TestImages.Png()) };
        send.Headers.Add("Origin", "https://records.example");
        HttpResponseMessage sent = await anyone.SendAsync(send, ct);
        Assert.Equal(HttpStatusCode.OK, sent.StatusCode);
        Assert.Equal("*", Assert.Single(sent.Headers.GetValues("Access-Control-Allow-Origin")));

        using HttpRequestMessage elsewhere = Preflight($"http://localhost/api/citations/{citationId}/media");
        Assert.False((await anyone.SendAsync(elsewhere, ct)).Headers.Contains("Access-Control-Allow-Origin"));
    }
}

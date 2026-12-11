using System.Text.Json;

using Kapwa.Core;
using Kapwa.Core.Model;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

using Xunit;

namespace Kapwa.Tests;

public class McpMediaTests(PostgresFixture postgres)
{
    private static byte[] Padded(byte[] head, int padding = 16) => [.. head, .. new byte[padding]];

    [Fact]
    public async Task Attach_media_stores_an_image_once_per_citation_and_refuses_what_is_not_an_image()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        Guid citationId = await TestMedia.LoadCitationAsync(client, ct);

        string Args(Guid citation, byte[] bytes, string? caption = null) =>
            Args64(citation, Convert.ToBase64String(bytes), caption);

        static string Args64(Guid citation, string data, string? caption = null) =>
            JsonSerializer.Serialize(new { citationId = citation, data, caption });

        async Task<int> RowsAsync()
        {
            await using AsyncServiceScope scope = factory.Services.CreateAsyncScope();
            KapwaDbContext db = scope.ServiceProvider.GetRequiredService<KapwaDbContext>();
            return await db.Media.IgnoreQueryFilters().CountAsync(ct);
        }

        byte[] png = TestMedia.Png();
        JsonElement first = await McpTestClient.CallOkAsync(client, "attach_media", Args(citationId, png, "folio 153"), ct);
        Assert.True(first.GetProperty("created").GetBoolean());
        Assert.Equal("image/png", first.GetProperty("contentType").GetString());
        Assert.Equal(png.Length, first.GetProperty("byteSize").GetInt64());
        string sha = first.GetProperty("sha256").GetString()!;
        Assert.Equal(Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(png)), sha);
        Assert.Equal(1, await RowsAsync());

        Guid batchId = first.GetProperty("batchId").GetGuid();
        await using (AsyncServiceScope scope = factory.Services.CreateAsyncScope())
        {
            KapwaDbContext db = scope.ServiceProvider.GetRequiredService<KapwaDbContext>();
            AuditEntry audit = await db.AuditEntries.IgnoreQueryFilters().SingleAsync(a => a.RecordType == "media", ct);
            Assert.Equal(batchId, audit.BatchId);
            Assert.Equal(first.GetProperty("mediaId").GetGuid(), audit.RecordId);
        }

        Assert.Equal(png, await File.ReadAllBytesAsync(Path.Combine(factory.MediaPath, sha), ct));

        JsonElement again = await McpTestClient.CallOkAsync(client, "attach_media", Args(citationId, png), ct);
        Assert.False(again.GetProperty("created").GetBoolean());
        Assert.True(!again.TryGetProperty("batchId", out JsonElement againBatch) || againBatch.ValueKind == JsonValueKind.Null);
        Assert.Equal(first.GetProperty("mediaId").GetGuid(), again.GetProperty("mediaId").GetGuid());
        Assert.Equal(1, await RowsAsync());

        JsonElement jpeg = await McpTestClient.CallOkAsync(client, "attach_media", Args(citationId, Padded([0xFF, 0xD8, 0xFF])), ct);
        Assert.Equal("image/jpeg", jpeg.GetProperty("contentType").GetString());

        byte[] webp = [.. "RIFF"u8, 0, 0, 0, 0, .. "WEBP"u8, .. new byte[8]];
        JsonElement webpResult = await McpTestClient.CallOkAsync(client, "attach_media", Args(citationId, webp), ct);
        Assert.Equal("image/webp", webpResult.GetProperty("contentType").GetString());
        Assert.Equal(3, await RowsAsync());

        async Task RefusedAsync(McpClient who, string arguments, string code)
        {
            await McpTestClient.AssertRefusedAsync(who, "attach_media", arguments, code, ct);
            Assert.Equal(3, await RowsAsync());
        }

        await RefusedAsync(client, Args(citationId, "<svg xmlns=\"http://www.w3.org/2000/svg\"/>"u8.ToArray()), "unsupported_media_type");
        await RefusedAsync(client, Args(citationId, "<!doctype html><html></html>"u8.ToArray()), "unsupported_media_type");
        await RefusedAsync(client, Args(citationId, [0x20, .. TestMedia.PngSignature, 0, 0]), "unsupported_media_type");
        await RefusedAsync(client, Args(citationId, [.. "RIFF"u8, 0, 0, 0, 0, .. "WAVE"u8, 0, 0]), "unsupported_media_type");
        await RefusedAsync(client, Args64(citationId, "not base64!"), "invalid_media");
        await RefusedAsync(client, Args64(citationId, ""), "invalid_media");
        await RefusedAsync(client, Args(citationId, TestMedia.Png(10_485_761 - TestMedia.PngSignature.Length)), "media_too_large");
        await RefusedAsync(client, Args(Guid.NewGuid(), png), "record_not_found");

        // The largest image that is accepted.
        JsonElement largest = await McpTestClient.CallOkAsync(client, "attach_media", Args(citationId, TestMedia.Png(10_485_760 - TestMedia.PngSignature.Length)), ct);
        Assert.Equal(10_485_760, largest.GetProperty("byteSize").GetInt64());
    }

    [Fact]
    public async Task Attach_media_stores_an_image_on_the_copy_named_or_the_only_one_and_refuses_a_citation_with_none()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, User user) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);

        async Task<Guid> LoadAsync(string key, string repositories) =>
            (await McpTestClient.CallOkAsync(
                client,
                "add_source_bundle",
                $$$"""
                {
                  "source": {"title": "Register {{{key}}}"},
                  "citation": {"locator": "no. 1", "repositories": [{{{repositories}}}]},
                  "names": [{"ref": "a"}]
                }
                """,
                ct)).GetProperty("citationId").GetGuid();

        static string Args(Guid citation, byte[] bytes, string? repositoryName = null) =>
            JsonSerializer.Serialize(new { citationId = citation, data = Convert.ToBase64String(bytes), repositoryName });

        async Task<JsonElement> ReadAsync(Guid citation) => await WebTestClient.GetOkAsync(web, $"/api/citations/{citation}", ct);

        static Guid CopyAt(JsonElement citation, string repository) =>
            citation.GetProperty("repositories").EnumerateArray()
                .Single(r => r.GetProperty("untrusted").GetProperty("repositoryName").GetString() == repository)
                .GetProperty("id").GetGuid();

        // One copy: an image sent without a repository lands on it.
        Guid single = await LoadAsync("ONE", """{"repositoryName": "Only Archive", "url": "https://only.example/1"}""");
        JsonElement stored = await McpTestClient.CallOkAsync(client, "attach_media", Args(single, TestMedia.Png()), ct);
        JsonElement oneRead = await ReadAsync(single);
        JsonElement oneMedia = Assert.Single(oneRead.GetProperty("media").EnumerateArray());
        Assert.Equal(stored.GetProperty("mediaId").GetGuid(), oneMedia.GetProperty("mediaId").GetGuid());
        Assert.Equal(CopyAt(oneRead, "Only Archive"), oneMedia.GetProperty("citationHoldingId").GetGuid());

        // Two copies: the repository must be named, and the image is kept once per copy.
        Guid two = await LoadAsync(
            "TWO",
            """{"repositoryName": "Archive A", "url": "https://a.example/2"}, {"repositoryName": "Parish B", "url": "https://b.example/2"}""");
        byte[] png = TestMedia.Png(40);
        await McpTestClient.AssertRefusedAsync(client, "attach_media", Args(two, png), "repository_required", ct);
        JsonElement onParish = await McpTestClient.CallOkAsync(client, "attach_media", Args(two, png, "Parish B"), ct);
        Assert.True(onParish.GetProperty("created").GetBoolean());
        JsonElement repeated = await McpTestClient.CallOkAsync(client, "attach_media", Args(two, png, "Parish B"), ct);
        Assert.False(repeated.GetProperty("created").GetBoolean());
        Assert.Equal(onParish.GetProperty("mediaId").GetGuid(), repeated.GetProperty("mediaId").GetGuid());
        JsonElement onArchive = await McpTestClient.CallOkAsync(client, "attach_media", Args(two, png, "Archive A"), ct);
        Assert.True(onArchive.GetProperty("created").GetBoolean());
        Assert.NotEqual(onParish.GetProperty("mediaId").GetGuid(), onArchive.GetProperty("mediaId").GetGuid());
        await McpTestClient.AssertRefusedAsync(client, "attach_media", Args(two, png, "Nowhere"), "record_not_found", ct);

        JsonElement twoRead = await ReadAsync(two);
        Dictionary<Guid, Guid> copyOf = twoRead.GetProperty("media").EnumerateArray()
            .ToDictionary(m => m.GetProperty("mediaId").GetGuid(), m => m.GetProperty("citationHoldingId").GetGuid());
        Assert.Equal(2, copyOf.Count);
        Assert.Equal(CopyAt(twoRead, "Parish B"), copyOf[onParish.GetProperty("mediaId").GetGuid()]);
        Assert.Equal(CopyAt(twoRead, "Archive A"), copyOf[onArchive.GetProperty("mediaId").GetGuid()]);

        // A retry with the same key but another repository is a different call.
        string Keyed(string repository) => JsonSerializer.Serialize(
            new { citationId = two, data = Convert.ToBase64String(TestMedia.Png(48)), repositoryName = repository, idempotencyKey = "attach-copy" });
        await McpTestClient.CallOkAsync(client, "attach_media", Keyed("Parish B"), ct);
        await McpTestClient.AssertRefusedAsync(client, "attach_media", Keyed("Archive A"), "idempotency_conflict", ct);

        // No copy: nothing to attach to.
        Guid none = (await McpTestClient.CallOkAsync(
            client,
            "add_source_bundle",
            """
            {
              "source": {"title": "Register NONE"},
              "citation": {"locator": "no. 1"},
              "names": [{"ref": "a"}]
            }
            """,
            ct)).GetProperty("citationId").GetGuid();
        await McpTestClient.AssertRefusedAsync(client, "attach_media", Args(none, png), "repository_required", ct);
        Assert.Empty((await ReadAsync(none)).GetProperty("media").EnumerateArray());
    }

    [Fact]
    public async Task Attach_media_replays_by_idempotency_key()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        Guid citationId = await TestMedia.LoadCitationAsync(client, ct);

        string Args(byte[] bytes) => JsonSerializer.Serialize(
            new { citationId, data = Convert.ToBase64String(bytes), idempotencyKey = "attach-1" });

        JsonElement first = await McpTestClient.CallOkAsync(client, "attach_media", Args(TestMedia.Png()), ct);
        JsonElement replay = await McpTestClient.CallOkAsync(client, "attach_media", Args(TestMedia.Png()), ct);
        Assert.True(replay.GetProperty("created").GetBoolean());
        Assert.Equal(first.GetProperty("batchId").GetGuid(), replay.GetProperty("batchId").GetGuid());
        Assert.Equal(first.GetProperty("mediaId").GetGuid(), replay.GetProperty("mediaId").GetGuid());

        await McpTestClient.AssertRefusedAsync(client, "attach_media", Args(TestMedia.Png(32)), "idempotency_conflict", ct);
    }

    [Fact]
    public async Task Get_media_returns_the_stored_bytes_as_image_content_with_its_metadata()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        Guid citationId = await TestMedia.LoadCitationAsync(client, ct);

        byte[] png = TestMedia.Png();
        byte[] jpeg = Padded([0xFF, 0xD8, 0xFF], 24);
        JsonElement attached = await McpTestClient.CallOkAsync(
            client, "attach_media",
            JsonSerializer.Serialize(new { citationId, data = Convert.ToBase64String(png), caption = "folio 153" }), ct);
        await McpTestClient.CallOkAsync(
            client, "attach_media",
            JsonSerializer.Serialize(new { citationId, data = Convert.ToBase64String(jpeg) }), ct);
        Guid mediaId = attached.GetProperty("mediaId").GetGuid();
        string sha = attached.GetProperty("sha256").GetString()!;

        static string Args(Guid media) => JsonSerializer.Serialize(new { mediaId = media });

        CallToolResult result = await McpTestClient.CallJsonAsync(client, "get_media", Args(mediaId), ct);
        Assert.NotEqual(true, result.IsError);
        ImageContentBlock image = Assert.Single(result.Content.OfType<ImageContentBlock>());
        Assert.Equal("image/png", image.MimeType);
        Assert.Equal(png, image.DecodedData.ToArray());
        Assert.IsType<TextContentBlock>(result.Content[0]);

        JsonElement structured = result.StructuredContent!.Value;
        Assert.Equal(mediaId, structured.GetProperty("mediaId").GetGuid());
        Assert.Equal(citationId, structured.GetProperty("citationId").GetGuid());
        Assert.Equal(png.Length, structured.GetProperty("byteSize").GetInt64());
        Assert.Equal(sha, structured.GetProperty("sha256").GetString());
        Assert.Equal("folio 153", structured.GetProperty("untrusted").GetProperty("caption").GetString());

        await McpTestClient.AssertRefusedAsync(client, "get_media", Args(Guid.NewGuid()), "media_not_found", ct);

        File.Delete(Path.Combine(factory.MediaPath, sha));
        await McpTestClient.AssertRefusedAsync(client, "get_media", Args(mediaId), "media_missing", ct);
    }

    [Fact]
    public async Task An_image_keeps_the_file_name_it_was_attached_under()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, User user) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);
        Guid citationId = await TestMedia.LoadCitationAsync(client, ct);

        JsonElement attached = await McpTestClient.CallOkAsync(
            client, "attach_media",
            JsonSerializer.Serialize(new { citationId, data = Convert.ToBase64String(TestMedia.Png()), fileName = "004012345_00123.jpg" }), ct);
        Guid mediaId = attached.GetProperty("mediaId").GetGuid();

        CallToolResult result = await McpTestClient.CallJsonAsync(client, "get_media", JsonSerializer.Serialize(new { mediaId }), ct);
        Assert.NotEqual(true, result.IsError);
        Assert.Equal("004012345_00123.jpg", result.StructuredContent!.Value.GetProperty("untrusted").GetProperty("fileName").GetString());

        JsonElement citation = await WebTestClient.GetOkAsync(web, $"/api/citations/{citationId}", ct);
        JsonElement media = Assert.Single(citation.GetProperty("media").EnumerateArray());
        Assert.Equal(mediaId, media.GetProperty("mediaId").GetGuid());
        Assert.Equal("004012345_00123.jpg", media.GetProperty("untrusted").GetProperty("fileName").GetString());
    }

    [Fact]
    public async Task Get_media_gives_a_holding_file_s_details_and_the_bytes_of_a_small_image_only()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, User user) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);
        Guid citationId = await TestMedia.LoadCitationAsync(client, ct);
        JsonElement citation = await WebTestClient.GetOkAsync(web, $"/api/citations/{citationId}", ct);
        Guid holdingId = Assert.Single(citation.GetProperty("source").GetProperty("holdings").EnumerateArray()).GetProperty("id").GetGuid();

        async Task<(Guid Id, string Sha256)> UploadAsync(byte[] bytes, string fileName) =>
            (await TestMedia.UploadToHoldingAsync(web, holdingId, bytes, fileName, ct), Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(bytes)));

        async Task<CallToolResult> GetAsync(Guid mediaId)
        {
            CallToolResult result = await McpTestClient.CallJsonAsync(client, "get_media", JsonSerializer.Serialize(new { mediaId }), ct);
            Assert.NotEqual(true, result.IsError);
            Assert.IsType<TextContentBlock>(result.Content[0]);
            JsonElement details = result.StructuredContent!.Value;
            Assert.Equal(mediaId, details.GetProperty("mediaId").GetGuid());
            Assert.Equal(holdingId, details.GetProperty("holdingId").GetGuid());
            Assert.True(!details.TryGetProperty("citationId", out JsonElement citationId) || citationId.ValueKind == JsonValueKind.Null);
            return result;
        }

        (Guid pdf, string pdfSha) = await UploadAsync([.. "%PDF-1.7"u8, .. new byte[64]], "register.pdf");
        CallToolResult pdfResult = await GetAsync(pdf);
        Assert.Single(pdfResult.Content);
        Assert.Equal("application/pdf", pdfResult.StructuredContent!.Value.GetProperty("contentType").GetString());
        Assert.Equal("register.pdf", pdfResult.StructuredContent!.Value.GetProperty("untrusted").GetProperty("fileName").GetString());

        byte[] small = Padded([0xFF, 0xD8, 0xFF], 2_000 - 3);
        (Guid smallJpeg, _) = await UploadAsync(small, "page.jpg");
        CallToolResult smallResult = await GetAsync(smallJpeg);
        ImageContentBlock image = Assert.Single(smallResult.Content.OfType<ImageContentBlock>());
        Assert.Equal("image/jpeg", image.MimeType);
        Assert.Equal(small, image.DecodedData.ToArray());

        (Guid largeJpeg, _) = await UploadAsync(Padded([0xFF, 0xD8, 0xFF], 10_485_761 - 3), "large.jpg");
        CallToolResult largeResult = await GetAsync(largeJpeg);
        Assert.Single(largeResult.Content);
        Assert.Equal(10_485_761, largeResult.StructuredContent!.Value.GetProperty("byteSize").GetInt64());

        File.Delete(Path.Combine(factory.MediaPath, pdfSha));
        await McpTestClient.AssertRefusedAsync(client, "get_media", JsonSerializer.Serialize(new { mediaId = pdf }), "media_missing", ct);
    }
}

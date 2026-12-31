using System.Text.Json;

using Kapwa.Core;
using Kapwa.Core.Model;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

using Xunit;

namespace Kapwa.Tests.Integration.Mcp;

public class MediaTests(PostgresFixture postgres)
{
    private static byte[] Padded(byte[] head, int padding = 16) => [.. head, .. new byte[padding]];

    [Fact]
    public async Task Attach_citation_image_stores_an_image_once_per_citation_and_refuses_what_is_not_an_image()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        Guid citationId = await TestMedia.LoadCitationAsync(client, ct);

        string Args(Guid citation, byte[] bytes, string? name = null) =>
            Args64(citation, Convert.ToBase64String(bytes), name);

        static string Args64(Guid citation, string data, string? name = null) =>
            JsonSerializer.Serialize(new { citationId = citation, data, name });

        async Task<int> RowsAsync()
        {
            await using AsyncServiceScope scope = factory.Services.CreateAsyncScope();
            KapwaDbContext db = scope.ServiceProvider.GetRequiredService<KapwaDbContext>();
            return await db.CitationImages.IgnoreQueryFilters().CountAsync(ct);
        }

        byte[] png = TestImages.Png();
        JsonElement first = await McpTestClient.CallOkAsync(client, "attach_citation_image", Args(citationId, png, "folio 153"), ct);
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
            AuditEntry audit = await db.AuditEntries.IgnoreQueryFilters().SingleAsync(a => a.RecordType == "citation_image", ct);
            Assert.Equal(batchId, audit.BatchId);
            Assert.Equal(first.GetProperty("mediaId").GetGuid(), audit.RecordId);
        }

        Assert.Equal(png, await File.ReadAllBytesAsync(factory.StoredFilePath(sha), ct));

        JsonElement again = await McpTestClient.CallOkAsync(client, "attach_citation_image", Args(citationId, png), ct);
        Assert.False(again.GetProperty("created").GetBoolean());
        Assert.True(!again.TryGetProperty("batchId", out JsonElement againBatch) || againBatch.ValueKind == JsonValueKind.Null);
        Assert.Equal(first.GetProperty("mediaId").GetGuid(), again.GetProperty("mediaId").GetGuid());
        Assert.Equal(1, await RowsAsync());

        JsonElement jpeg = await McpTestClient.CallOkAsync(client, "attach_citation_image", Args(citationId, Padded([0xFF, 0xD8, 0xFF])), ct);
        Assert.Equal("image/jpeg", jpeg.GetProperty("contentType").GetString());

        byte[] webp = [.. "RIFF"u8, 0, 0, 0, 0, .. "WEBP"u8, .. new byte[8]];
        JsonElement webpResult = await McpTestClient.CallOkAsync(client, "attach_citation_image", Args(citationId, webp), ct);
        Assert.Equal("image/webp", webpResult.GetProperty("contentType").GetString());
        Assert.Equal(3, await RowsAsync());

        async Task RefusedAsync(McpClient who, string arguments, string code)
        {
            await McpTestClient.AssertRefusedAsync(who, "attach_citation_image", arguments, code, ct);
            Assert.Equal(3, await RowsAsync());
        }

        await RefusedAsync(client, Args(citationId, "<svg xmlns=\"http://www.w3.org/2000/svg\"/>"u8.ToArray()), "unsupported_media_type");
        await RefusedAsync(client, Args(citationId, "<!doctype html><html></html>"u8.ToArray()), "unsupported_media_type");
        await RefusedAsync(client, Args(citationId, [0x20, .. TestImages.PngSignature, 0, 0]), "unsupported_media_type");
        await RefusedAsync(client, Args(citationId, [.. "RIFF"u8, 0, 0, 0, 0, .. "WAVE"u8, 0, 0]), "unsupported_media_type");
        await RefusedAsync(client, Args64(citationId, "not base64!"), "invalid_media");
        await RefusedAsync(client, Args64(citationId, ""), "invalid_media");
        await RefusedAsync(client, Args(citationId, TestImages.Png(10_485_761 - TestImages.PngSignature.Length)), "media_too_large");
        await RefusedAsync(client, Args(Guid.NewGuid(), png), "record_not_found");

        // The largest image that is accepted.
        JsonElement largest = await McpTestClient.CallOkAsync(client, "attach_citation_image", Args(citationId, TestImages.Png(10_485_760 - TestImages.PngSignature.Length)), ct);
        Assert.Equal(10_485_760, largest.GetProperty("byteSize").GetInt64());
    }

    [Fact]
    public async Task Attach_citation_image_names_the_copy_given_or_the_only_one_and_takes_an_image_on_a_citation_with_none()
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
                "add_citation",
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
        JsonElement stored = await McpTestClient.CallOkAsync(client, "attach_citation_image", Args(single, TestImages.Png()), ct);
        JsonElement oneRead = await ReadAsync(single);
        JsonElement oneMedia = Assert.Single(oneRead.GetProperty("media").EnumerateArray());
        Assert.Equal(stored.GetProperty("mediaId").GetGuid(), oneMedia.GetProperty("mediaId").GetGuid());
        Assert.Equal(CopyAt(oneRead, "Only Archive"), oneMedia.GetProperty("citationHoldingId").GetGuid());

        // Two copies: the image names the copy given or none, and is kept once per citation.
        Guid two = await LoadAsync(
            "TWO",
            """{"repositoryName": "Archive A", "url": "https://a.example/2"}, {"repositoryName": "Parish B", "url": "https://b.example/2"}""");
        byte[] png = TestImages.Png(40);
        JsonElement onParish = await McpTestClient.CallOkAsync(client, "attach_citation_image", Args(two, png, "Parish B"), ct);
        Assert.True(onParish.GetProperty("created").GetBoolean());
        JsonElement repeated = await McpTestClient.CallOkAsync(client, "attach_citation_image", Args(two, png, "Parish B"), ct);
        Assert.False(repeated.GetProperty("created").GetBoolean());
        Assert.Equal(onParish.GetProperty("mediaId").GetGuid(), repeated.GetProperty("mediaId").GetGuid());
        JsonElement onArchive = await McpTestClient.CallOkAsync(client, "attach_citation_image", Args(two, png, "Archive A"), ct);
        Assert.False(onArchive.GetProperty("created").GetBoolean());
        Assert.Equal(onParish.GetProperty("mediaId").GetGuid(), onArchive.GetProperty("mediaId").GetGuid());
        await McpTestClient.AssertRefusedAsync(client, "attach_citation_image", Args(two, png, "Nowhere"), "record_not_found", ct);

        JsonElement twoRead = await ReadAsync(two);
        JsonElement parishImage = Assert.Single(twoRead.GetProperty("media").EnumerateArray());
        Assert.Equal(onParish.GetProperty("mediaId").GetGuid(), parishImage.GetProperty("mediaId").GetGuid());
        Assert.Equal(CopyAt(twoRead, "Parish B"), parishImage.GetProperty("citationHoldingId").GetGuid());

        // Naming no repository on two copies names none.
        JsonElement unnamed = await McpTestClient.CallOkAsync(client, "attach_citation_image", Args(two, TestImages.Png(41)), ct);
        Assert.True(unnamed.GetProperty("created").GetBoolean());
        JsonElement unnamedImage = (await ReadAsync(two)).GetProperty("media").EnumerateArray()
            .Single(m => m.GetProperty("mediaId").GetGuid() == unnamed.GetProperty("mediaId").GetGuid());
        Assert.Null(TestMedia.CopyOf(unnamedImage));

        // No copy: the image is on the citation and names no copy.
        Guid noCopies = (await McpTestClient.CallOkAsync(
            client,
            "add_citation",
            """
            {
              "source": {"title": "Register NONE"},
              "citation": {"locator": "no. 1"},
              "names": [{"ref": "a"}]
            }
            """,
            ct)).GetProperty("citationId").GetGuid();
        JsonElement bare = await McpTestClient.CallOkAsync(client, "attach_citation_image", Args(noCopies, png), ct);
        Assert.True(bare.GetProperty("created").GetBoolean());
        JsonElement bareImage = Assert.Single((await ReadAsync(noCopies)).GetProperty("media").EnumerateArray());
        Assert.Equal(bare.GetProperty("mediaId").GetGuid(), bareImage.GetProperty("mediaId").GetGuid());
        Assert.Null(TestMedia.CopyOf(bareImage));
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

        byte[] png = TestImages.Png();
        byte[] jpeg = Padded([0xFF, 0xD8, 0xFF], 24);
        JsonElement attached = await McpTestClient.CallOkAsync(
            client, "attach_citation_image",
            JsonSerializer.Serialize(new { citationId, data = Convert.ToBase64String(png), name = "folio 153" }), ct);
        await McpTestClient.CallOkAsync(
            client, "attach_citation_image",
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
        Assert.Equal("folio 153", structured.GetProperty("untrusted").GetProperty("name").GetString());

        await McpTestClient.AssertRefusedAsync(client, "get_media", Args(Guid.NewGuid()), "media_not_found", ct);

        File.Delete(factory.StoredFilePath(sha));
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
            client, "attach_citation_image",
            JsonSerializer.Serialize(new { citationId, data = Convert.ToBase64String(TestImages.Png()), fileName = "004012345_00123.jpg" }), ct);
        Guid mediaId = attached.GetProperty("mediaId").GetGuid();

        CallToolResult result = await McpTestClient.CallJsonAsync(client, "get_media", JsonSerializer.Serialize(new { mediaId }), ct);
        Assert.NotEqual(true, result.IsError);
        Assert.Equal("004012345_00123.jpg", result.StructuredContent!.Value.GetProperty("untrusted").GetProperty("originalFileName").GetString());

        JsonElement citation = await WebTestClient.GetOkAsync(web, $"/api/citations/{citationId}", ct);
        JsonElement media = Assert.Single(citation.GetProperty("media").EnumerateArray());
        Assert.Equal(mediaId, media.GetProperty("mediaId").GetGuid());
        Assert.Equal("004012345_00123.jpg", media.GetProperty("untrusted").GetProperty("originalFileName").GetString());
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
        Guid sourceId = citation.GetProperty("source").GetProperty("id").GetGuid();
        Guid holdingId = Assert.Single(citation.GetProperty("source").GetProperty("holdings").EnumerateArray()).GetProperty("id").GetGuid();

        async Task<(Guid Id, string Sha256)> UploadAsync(byte[] bytes, string fileName) =>
            (await TestMedia.UploadToSourceAsync(web, sourceId, holdingId, bytes, fileName, ct), Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(bytes)));

        async Task<CallToolResult> GetAsync(Guid mediaId)
        {
            CallToolResult result = await McpTestClient.CallJsonAsync(client, "get_media", JsonSerializer.Serialize(new { mediaId }), ct);
            Assert.NotEqual(true, result.IsError);
            Assert.IsType<TextContentBlock>(result.Content[0]);
            JsonElement details = result.StructuredContent!.Value;
            Assert.Equal(mediaId, details.GetProperty("mediaId").GetGuid());
            Assert.Equal(sourceId, details.GetProperty("sourceId").GetGuid());
            Assert.Equal([holdingId], details.GetProperty("holdingIds").EnumerateArray().Select(h => h.GetGuid()).ToArray());
            Assert.True(!details.TryGetProperty("citationId", out JsonElement citationId) || citationId.ValueKind == JsonValueKind.Null);
            return result;
        }

        (Guid pdf, string pdfSha) = await UploadAsync([.. "%PDF-1.7"u8, .. new byte[64]], "register.pdf");
        CallToolResult pdfResult = await GetAsync(pdf);
        Assert.Single(pdfResult.Content);
        Assert.Equal("application/pdf", pdfResult.StructuredContent!.Value.GetProperty("contentType").GetString());
        Assert.Equal("register.pdf", pdfResult.StructuredContent!.Value.GetProperty("untrusted").GetProperty("originalFileName").GetString());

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

        File.Delete(factory.StoredFilePath(pdfSha));
        await McpTestClient.AssertRefusedAsync(client, "get_media", JsonSerializer.Serialize(new { mediaId = pdf }), "media_missing", ct);
    }
}

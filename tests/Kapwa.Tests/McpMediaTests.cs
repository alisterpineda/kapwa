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
    private static readonly byte[] PngSignature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    private static byte[] Png(int padding = 16) => [.. PngSignature, .. new byte[padding]];

    private static byte[] Padded(byte[] head, int padding = 16) => [.. head, .. new byte[padding]];

    [Fact]
    public async Task Attach_media_stores_an_image_once_per_citation_and_refuses_what_is_not_an_image()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, User user, _) = await TestTokens.MintAsync(factory, TokenScope.ReadWrite);
        (string readToken, _, _) = await TestTokens.MintAsync(factory, TokenScope.ReadOnly, userName: user.UserName);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        await using McpClient readClient = await McpTestClient.ConnectAsync(factory, readToken);
        Guid treeId = await McpTestClient.CreateTreeAsync(client, ct);
        Guid otherTreeId = await McpTestClient.CreateTreeAsync(client, ct);
        Guid citationId = await LoadCitationAsync(client, treeId, ct);
        Guid otherCitationId = await LoadCitationAsync(client, otherTreeId, ct);

        string Args(Guid tree, Guid citation, byte[] bytes, string? caption = null) =>
            Args64(tree, citation, Convert.ToBase64String(bytes), caption);

        static string Args64(Guid tree, Guid citation, string data, string? caption = null) =>
            JsonSerializer.Serialize(new { treeId = tree, citationId = citation, data, caption });

        async Task<int> RowsAsync()
        {
            await using AsyncServiceScope scope = factory.Services.CreateAsyncScope();
            KapwaDbContext db = scope.ServiceProvider.GetRequiredService<KapwaDbContext>();
            return await db.Media.IgnoreQueryFilters().CountAsync(ct);
        }

        byte[] png = Png();
        JsonElement first = await McpTestClient.CallOkAsync(client, "attach_media", Args(treeId, citationId, png, "folio 153"), ct);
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

        Assert.Equal(png, await File.ReadAllBytesAsync(Path.Combine(factory.MediaPath, treeId.ToString(), sha), ct));

        JsonElement again = await McpTestClient.CallOkAsync(client, "attach_media", Args(treeId, citationId, png), ct);
        Assert.False(again.GetProperty("created").GetBoolean());
        Assert.True(!again.TryGetProperty("batchId", out JsonElement againBatch) || againBatch.ValueKind == JsonValueKind.Null);
        Assert.Equal(first.GetProperty("mediaId").GetGuid(), again.GetProperty("mediaId").GetGuid());
        Assert.Equal(1, await RowsAsync());

        JsonElement jpeg = await McpTestClient.CallOkAsync(client, "attach_media", Args(treeId, citationId, Padded([0xFF, 0xD8, 0xFF])), ct);
        Assert.Equal("image/jpeg", jpeg.GetProperty("contentType").GetString());

        byte[] webp = [.. "RIFF"u8, 0, 0, 0, 0, .. "WEBP"u8, .. new byte[8]];
        JsonElement webpResult = await McpTestClient.CallOkAsync(client, "attach_media", Args(treeId, citationId, webp), ct);
        Assert.Equal("image/webp", webpResult.GetProperty("contentType").GetString());
        Assert.Equal(3, await RowsAsync());

        async Task RefusedAsync(McpClient who, string arguments, string code)
        {
            await McpTestClient.AssertRefusedAsync(who, "attach_media", arguments, code, ct);
            Assert.Equal(3, await RowsAsync());
        }

        await RefusedAsync(client, Args(treeId, citationId, "<svg xmlns=\"http://www.w3.org/2000/svg\"/>"u8.ToArray()), "unsupported_media_type");
        await RefusedAsync(client, Args(treeId, citationId, "<!doctype html><html></html>"u8.ToArray()), "unsupported_media_type");
        await RefusedAsync(client, Args(treeId, citationId, [0x20, .. PngSignature, 0, 0]), "unsupported_media_type");
        await RefusedAsync(client, Args(treeId, citationId, [.. "RIFF"u8, 0, 0, 0, 0, .. "WAVE"u8, 0, 0]), "unsupported_media_type");
        await RefusedAsync(client, Args64(treeId, citationId, "not base64!"), "invalid_media");
        await RefusedAsync(client, Args64(treeId, citationId, ""), "invalid_media");
        await RefusedAsync(client, Args(treeId, citationId, Png(10_485_761 - PngSignature.Length)), "media_too_large");
        await RefusedAsync(client, Args(treeId, otherCitationId, png), "record_not_found");
        await RefusedAsync(readClient, Args(treeId, citationId, Png(32)), "forbidden_scope");

        // The largest image that is accepted.
        JsonElement largest = await McpTestClient.CallOkAsync(client, "attach_media", Args(treeId, citationId, Png(10_485_760 - PngSignature.Length)), ct);
        Assert.Equal(10_485_760, largest.GetProperty("byteSize").GetInt64());
    }

    [Fact]
    public async Task Attach_media_replays_by_idempotency_key()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _, _) = await TestTokens.MintAsync(factory, TokenScope.ReadWrite);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        Guid treeId = await McpTestClient.CreateTreeAsync(client, ct);
        Guid citationId = await LoadCitationAsync(client, treeId, ct);

        string Args(byte[] bytes) => JsonSerializer.Serialize(
            new { treeId, citationId, data = Convert.ToBase64String(bytes), idempotencyKey = "attach-1" });

        JsonElement first = await McpTestClient.CallOkAsync(client, "attach_media", Args(Png()), ct);
        JsonElement replay = await McpTestClient.CallOkAsync(client, "attach_media", Args(Png()), ct);
        Assert.True(replay.GetProperty("created").GetBoolean());
        Assert.Equal(first.GetProperty("batchId").GetGuid(), replay.GetProperty("batchId").GetGuid());
        Assert.Equal(first.GetProperty("mediaId").GetGuid(), replay.GetProperty("mediaId").GetGuid());

        await McpTestClient.AssertRefusedAsync(client, "attach_media", Args(Png(32)), "idempotency_conflict", ct);
    }

    [Fact]
    public async Task Get_media_returns_the_stored_bytes_as_image_content_with_its_metadata()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, User user, _) = await TestTokens.MintAsync(factory, TokenScope.ReadWrite);
        (string readToken, _, _) = await TestTokens.MintAsync(factory, TokenScope.ReadOnly, userName: user.UserName);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        await using McpClient readClient = await McpTestClient.ConnectAsync(factory, readToken);
        Guid treeId = await McpTestClient.CreateTreeAsync(client, ct);
        Guid otherTreeId = await McpTestClient.CreateTreeAsync(client, ct);
        Guid citationId = await LoadCitationAsync(client, treeId, ct);

        byte[] png = Png();
        byte[] jpeg = Padded([0xFF, 0xD8, 0xFF], 24);
        JsonElement attached = await McpTestClient.CallOkAsync(
            client, "attach_media",
            JsonSerializer.Serialize(new { treeId, citationId, data = Convert.ToBase64String(png), caption = "folio 153" }), ct);
        await McpTestClient.CallOkAsync(
            client, "attach_media",
            JsonSerializer.Serialize(new { treeId, citationId, data = Convert.ToBase64String(jpeg) }), ct);
        Guid mediaId = attached.GetProperty("mediaId").GetGuid();
        string sha = attached.GetProperty("sha256").GetString()!;

        static string Args(Guid tree, Guid media) => JsonSerializer.Serialize(new { treeId = tree, mediaId = media });

        foreach (McpClient who in new[] { client, readClient })
        {
            CallToolResult result = await McpTestClient.CallJsonAsync(who, "get_media", Args(treeId, mediaId), ct);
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
        }

        await McpTestClient.AssertRefusedAsync(client, "get_media", Args(otherTreeId, mediaId), "media_not_found", ct);
        await McpTestClient.AssertRefusedAsync(client, "get_media", Args(treeId, Guid.NewGuid()), "media_not_found", ct);

        File.Delete(Path.Combine(factory.MediaPath, treeId.ToString(), sha));
        await McpTestClient.AssertRefusedAsync(client, "get_media", Args(treeId, mediaId), "media_missing", ct);
    }

    private static async Task<Guid> LoadCitationAsync(McpClient client, Guid treeId, CancellationToken ct) =>
        (await McpTestClient.CallOkAsync(
            client,
            "add_source_bundle",
            $$$"""
            {
              "treeId": "{{{treeId}}}",
              "source": {"title": "Register"},
              "citation": {"film": "F", "imageNumber": "1", "entryNumber": "1"},
              "recordPersons": [{"ref": "a"}],
              "claims": [{"type": "baptism", "participants": [{"recordPerson": "a", "role": "child", "principal": true}]}]
            }
            """,
            ct)).GetProperty("citationId").GetGuid();
}
using System.Net.Http.Json;
using System.Text.Json;

using ModelContextProtocol.Client;

namespace Kapwa.Tests;

/// <summary>A stand-in image and a citation to attach it to, for the media tests.</summary>
public static class TestMedia
{
    public static readonly byte[] PngSignature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    public static byte[] Png(int padding = 16) => [.. PngSignature, .. new byte[padding]];

    // The copy a citation image read over the API was taken from, or null when it names none.
    public static Guid? CopyOf(JsonElement image) =>
        image.TryGetProperty("citationHoldingId", out JsonElement copy) && copy.ValueKind != JsonValueKind.Null ? copy.GetGuid() : null;

    public static async Task<Guid> LoadCitationAsync(McpClient client, CancellationToken ct) =>
        (await McpTestClient.CallOkAsync(
            client,
            "add_source_bundle",
            $$$"""
            {
              "source": {"title": "Register"},
              "citation": {"locator": "no. 1", "repositories": [{"repositoryName": "Register Archive"}]},
              "names": [{"ref": "a"}]
            }
            """,
            ct)).GetProperty("citationId").GetGuid();

    // Uploads an image onto a citation as the citation page does, and returns the new media ID.
    public static async Task<Guid> UploadToCitationAsync(HttpClient web, Guid citationId, byte[] bytes, CancellationToken ct)
    {
        HttpResponseMessage response = await WebTestClient.SendBytesAsync(web, $"/api/citations/{citationId}/media", bytes, "image/png", true, ct);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("id").GetGuid();
    }

    // Uploads a file onto a source as the source page does, listing the holding it came from when one is given, and returns the media ID.
    public static async Task<Guid> UploadToSourceAsync(
        HttpClient web, Guid sourceId, Guid? holdingId, byte[] bytes, string fileName, CancellationToken ct, string? caption = null)
    {
        HttpResponseMessage response = await WebTestClient.SendBytesAsync(
            web,
            $"/api/sources/{sourceId}/files?fileName={Uri.EscapeDataString(fileName)}{(holdingId is null ? "" : $"&holdingId={holdingId}")}{(caption is null ? "" : $"&caption={Uri.EscapeDataString(caption)}")}",
            bytes,
            "application/octet-stream",
            true,
            ct);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("id").GetGuid();
    }
}

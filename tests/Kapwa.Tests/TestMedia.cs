using System.Net.Http.Json;
using System.Text.Json;

using ModelContextProtocol.Client;

using SkiaSharp;

namespace Kapwa.Tests;

/// <summary>A stand-in image and a citation to attach it to, for the media tests.</summary>
public static class TestMedia
{
    public static readonly byte[] PngSignature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    public static byte[] Png(int padding = 16) => [.. PngSignature, .. new byte[padding]];

    // A JPEG of the given size: SOI, an APP0 segment, an SOF0 frame header, padding bytes and EOI. It is not decodable, only readable by its header.
    public static byte[] Jpeg(int width, int height, int padding = 0) =>
    [
        0xFF, 0xD8,
        0xFF, 0xE0, 0x00, 0x10, (byte)'J', (byte)'F', (byte)'I', (byte)'F', 0x00, 0x01, 0x01, 0x00, 0x00, 0x01, 0x00, 0x01, 0x00, 0x00,
        0xFF, 0xC0, 0x00, 0x11, 0x08, (byte)(height >> 8), (byte)height, (byte)(width >> 8), (byte)width, 0x03,
        0x01, 0x22, 0x00, 0x02, 0x11, 0x01, 0x03, 0x11, 0x01,
        .. new byte[padding],
        0xFF, 0xD9,
    ];

    // A decodable image of the given size and format: a red top-left quadrant on white.
    public static byte[] Image(int width, int height, SKEncodedImageFormat format)
    {
        using SKBitmap bitmap = new(width, height);
        using SKCanvas canvas = new(bitmap);
        canvas.Clear(SKColors.White);
        using SKPaint red = new() { Color = SKColors.Red };
        canvas.DrawRect(0, 0, width / 2f, height / 2f, red);
        using SKImage image = SKImage.FromBitmap(bitmap);
        using SKData data = image.Encode(format, 95);
        return data.ToArray();
    }

    // The JPEG with an EXIF APP1 segment, holding only an orientation, after its first two bytes.
    public static byte[] WithExifOrientation(byte[] jpeg, ushort orientation) =>
    [
        .. jpeg[..2],
        0xFF, 0xE1, 0x00, 0x22,
        (byte)'E', (byte)'x', (byte)'i', (byte)'f', 0x00, 0x00,
        0x49, 0x49, 0x2A, 0x00, 0x08, 0x00, 0x00, 0x00,
        0x01, 0x00,
        0x12, 0x01, 0x03, 0x00, 0x01, 0x00, 0x00, 0x00, (byte)orientation, (byte)(orientation >> 8), 0x00, 0x00,
        0x00, 0x00, 0x00, 0x00,
        .. jpeg[2..],
    ];

    // Saves a person's photo as the photo dialog does: a multipart form with the framed photo, what it was taken from and the frame,
    // and the antiforgery token in the header.
    public static Task<HttpResponseMessage> PhotoFormAsync(
        HttpClient web, Guid personId, byte[] photo, Guid? fromMediaId, Guid? fromCitationImageId, (double Left, double Top, double Width, double Height) frame, CancellationToken ct,
        byte[]? original = null, string originalFileName = "original.jpg", Guid? sourceId = null, string? sourceTitle = null)
    {
        MultipartFormDataContent form = new();
        ByteArrayContent file = new(photo);
        file.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("image/jpeg");
        form.Add(file, "photo", "photo.jpg");
        if (fromMediaId is { } mediaId)
        {
            form.Add(new StringContent(mediaId.ToString()), "fromMediaId");
        }

        if (fromCitationImageId is { } imageId)
        {
            form.Add(new StringContent(imageId.ToString()), "fromCitationImageId");
        }

        if (original is not null)
        {
            form.Add(new ByteArrayContent(original), "original", originalFileName);
        }

        if (sourceId is { } source)
        {
            form.Add(new StringContent(source.ToString()), "sourceId");
        }

        if (sourceTitle is not null)
        {
            form.Add(new StringContent(sourceTitle), "sourceTitle");
        }

        form.Add(new StringContent(frame.Left.ToString(System.Globalization.CultureInfo.InvariantCulture)), "frameLeft");
        form.Add(new StringContent(frame.Top.ToString(System.Globalization.CultureInfo.InvariantCulture)), "frameTop");
        form.Add(new StringContent(frame.Width.ToString(System.Globalization.CultureInfo.InvariantCulture)), "frameWidth");
        form.Add(new StringContent(frame.Height.ToString(System.Globalization.CultureInfo.InvariantCulture)), "frameHeight");
        return WebTestClient.SendAsync(web, HttpMethod.Post, $"/api/persons/{personId}/photo", form, true, ct);
    }

    // The copy a citation image read over the API was taken from, or null when it names none.
    public static Guid? CopyOf(JsonElement image) =>
        image.TryGetProperty("citationHoldingId", out JsonElement copy) && copy.ValueKind != JsonValueKind.Null ? copy.GetGuid() : null;

    public static async Task<Guid> LoadCitationAsync(McpClient client, CancellationToken ct) =>
        (await McpTestClient.CallOkAsync(
            client,
            "add_citation",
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
        HttpClient web, Guid sourceId, Guid? holdingId, byte[] bytes, string fileName, CancellationToken ct, string? name = null)
    {
        HttpResponseMessage response = await WebTestClient.SendBytesAsync(
            web,
            $"/api/sources/{sourceId}/files?fileName={Uri.EscapeDataString(fileName)}{(holdingId is null ? "" : $"&holdingId={holdingId}")}{(name is null ? "" : $"&name={Uri.EscapeDataString(name)}")}",
            bytes,
            "application/octet-stream",
            true,
            ct);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("id").GetGuid();
    }
}

using System.Net.Http.Json;
using System.Text.Json;

using ModelContextProtocol.Client;

namespace Kapwa.Tests.Integration.Support;

/// <summary>A stand-in image and a citation to attach it to, for the media tests.</summary>
public static class TestMedia
{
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

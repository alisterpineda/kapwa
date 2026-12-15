using System.Security.Claims;

using Kapwa.Api.Auth;
using Kapwa.Core.Media;
using Kapwa.Core.Reads;
using Kapwa.Core.Services;

using Microsoft.AspNetCore.Mvc;

namespace Kapwa.Api.Rest;

public static class MediaEndpoints
{
    public static IEndpointRouteBuilder MapMedia(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/media/{mediaId:guid}", GetAsync).RequireTreeRead();
        app.MapGet("/api/media/{mediaId:guid}/thumbnail/small", GetSmallThumbnailAsync).RequireTreeRead();
        app.MapPost("/api/citations/{citationId:guid}/media", AttachAsync).RequireTreeWrite();
        app.MapPost("/api/sources/{sourceId:guid}/files", AttachToSourceAsync)
            .RequireTreeWrite()
            .WithMetadata(new DisableRequestSizeLimitAttribute());
        app.MapPut("/api/media/{mediaId:guid}", UpdateAsync).RequireTreeWrite();
        app.MapDelete("/api/media/{mediaId:guid}", RemoveAsync).RequireTreeWrite();
        return app;
    }

    public sealed record MediaDetails(string? Name, string? Notes, Guid? CitationHoldingId, IReadOnlyList<Guid>? HoldingIds);

    private static async Task<IResult> UpdateAsync(ClaimsPrincipal user, MediaService media, Guid mediaId, MediaDetails details, CancellationToken ct)
    {
        await media.UpdateAsync(ActorClaims.ToWebActor(user), mediaId, details.Name, details.Notes, details.CitationHoldingId, details.HoldingIds ?? [], ct);
        return Results.NoContent();
    }

    private static async Task<IResult> AttachAsync(
        ClaimsPrincipal user, HttpRequest request, MediaService media, Guid citationId, string? name, Guid? citationHoldingId, string? fileName, CancellationToken ct)
    {
        // One byte past the limit is enough to show the image is too large.
        byte[] buffer = new byte[MediaSniffer.MaxBytes + 1];
        int length = await request.Body.ReadAtLeastAsync(buffer, buffer.Length, throwOnEndOfStream: false, ct);
        MediaResult result = await media.AttachBytesAsync(
            ActorClaims.ToWebActor(user), citationId, buffer.AsSpan(0, length).ToArray(), name, fileName, null, citationHoldingId, ct);
        return Results.Ok(new { id = result.MediaId, created = result.Created });
    }

    private static async Task<IResult> AttachToSourceAsync(
        ClaimsPrincipal user, HttpRequest request, MediaService media, Guid sourceId, Guid? holdingId, string? name, string? fileName, CancellationToken ct)
    {
        MediaResult result = await media.AttachToSourceAsync(ActorClaims.ToWebActor(user), sourceId, holdingId, request.Body, name, fileName, ct);
        return Results.Ok(new { id = result.MediaId, created = result.Created });
    }

    private static async Task<IResult> RemoveAsync(ClaimsPrincipal user, MediaService media, Guid mediaId, CancellationToken ct)
    {
        await media.RemoveAsync(ActorClaims.ToWebActor(user), mediaId, ct);
        return Results.NoContent();
    }

    private static async Task<IResult> GetAsync(
        ClaimsPrincipal user, HttpResponse response, MediaService media, Guid mediaId, CancellationToken ct)
    {
        (MediaView view, Stream content) = await media.OpenAsync(ActorClaims.ToReadActor(user), mediaId, ct);
        if (MediaSniffer.IsImage(view.ContentType))
        {
            return InlineImage(response, content, view.ContentType);
        }

        response.Headers["X-Content-Type-Options"] = "nosniff";
        response.Headers.CacheControl = "private, max-age=3600";
        response.Headers.ContentSecurityPolicy = "default-src 'none'; sandbox allow-downloads";
        return Results.File(content, view.ContentType, DownloadName(view.Untrusted.Name, view.Untrusted.OriginalFileName) ?? view.Sha256, enableRangeProcessing: true);
    }

    // A thumbnail is made from bytes that never change under their media ID, so the browser keeps it for good.
    private static async Task<IResult> GetSmallThumbnailAsync(
        ClaimsPrincipal user, HttpResponse response, MediaService media, Guid mediaId, CancellationToken ct)
    {
        Stream content = await media.OpenSmallThumbnailAsync(ActorClaims.ToReadActor(user), mediaId, ct);
        IResult result = InlineImage(response, content, "image/webp");
        response.Headers.CacheControl = "private, max-age=31536000, immutable";
        return result;
    }

    // A file downloads under its name, given back the original file name's extension when renaming dropped it, so it still opens.
    internal static string? DownloadName(string? name, string? originalFileName)
    {
        string extension = Path.GetExtension(originalFileName ?? "");
        if (name is null || extension.Length <= 1 || name.EndsWith(extension, StringComparison.OrdinalIgnoreCase))
        {
            return name ?? originalFileName;
        }

        return name + extension;
    }

    // A stored image shown in the page: never sniffed into another type, never run as a document, kept privately for an hour.
    internal static IResult InlineImage(HttpResponse response, Stream content, string contentType)
    {
        response.Headers["X-Content-Type-Options"] = "nosniff";
        response.Headers.CacheControl = "private, max-age=3600";
        response.Headers.ContentDisposition = "inline";
        response.Headers.ContentSecurityPolicy = "default-src 'none'";
        return Results.File(content, contentType);
    }
}

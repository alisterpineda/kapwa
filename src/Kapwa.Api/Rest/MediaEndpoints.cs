using System.Security.Claims;

using Kapwa.Api.Auth;
using Kapwa.Core;
using Kapwa.Core.Media;
using Kapwa.Core.Model;
using Kapwa.Core.Reads;
using Kapwa.Core.Services;
using Kapwa.Core.Writes;

using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Kapwa.Api.Rest;

public static class MediaEndpoints
{
    public const string UploadCorsPolicy = "MediaUpload";

    public static IEndpointRouteBuilder MapMedia(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/media/{mediaId:guid}", GetAsync).RequireTreeRead();
        app.MapGet("/api/media/{mediaId:guid}/thumbnail/small", GetSmallThumbnailAsync).RequireTreeRead();
        app.MapPost("/api/citations/{citationId:guid}/media", AttachAsync).RequireTreeWrite();

        // The address create_citation_image_upload or create_source_file_upload hands an agent. The token in it is the only
        // credential: there is no session and no antiforgery token, and a script on any site may send to it, since nothing but
        // the token lets it in. The server sets no size limit here, so the operator's cap is the only one on a source file: an
        // image is still read only to one byte past its own limit, and the token is checked before any of the body is read.
        app.MapPost("/api/media-uploads/{token}", UploadAsync)
            .AllowAnonymous()
            .RequireCors(UploadCorsPolicy)
            .AddEndpointFilter<RestRefusalFilter>()
            .WithMetadata(new DisableRequestSizeLimitAttribute());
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
        MediaResult result = await media.AttachBytesAsync(
            ActorClaims.ToWebActor(user), citationId, await ReadImageAsync(request, ct), name, fileName, null, citationHoldingId, ct);
        return Results.Ok(new { id = result.MediaId, created = result.Created });
    }

    // Stores the file sent to an upload address, as the user who asked for the address. The token is checked before any of the
    // body is read. A file that is refused or breaks off keeps its address, so it can be sent again; an address whose user may no
    // longer write is used up.
    private static async Task<IResult> UploadAsync(
        HttpRequest request, MediaUploadTickets tickets, MediaService media, KapwaDbContext db, string token, CancellationToken ct)
    {
        MediaUpload? upload = tickets.Take(token);
        if (upload is null)
        {
            return RestResults.NotFound(
                "upload_not_found", "No such upload: the address is wrong, has expired or has already stored its file. Ask for a new one with create_citation_image_upload or create_source_file_upload.");
        }

        try
        {
            // The role is read again, so an address outlives neither its user nor their right to write.
            UserRole role = await db.Users.Where(u => u.Id == upload.Actor.UserId).Select(u => u.Role).SingleOrDefaultAsync(ct);
            if (!KapwaPolicies.CanWrite(role))
            {
                return Results.Json(
                    new { code = "forbidden", message = "The user who asked for this upload may no longer write to the tree." },
                    statusCode: StatusCodes.Status403Forbidden);
            }

            // Only a multipart form wraps the file in something else. curl --data-binary calls its body a URL-encoded form and
            // still sends the file as it is, so what the request calls its body is otherwise ignored.
            if (request.ContentType?.TrimStart().StartsWith("multipart/", StringComparison.OrdinalIgnoreCase) == true)
            {
                throw new WriteRejectedException("invalid_media", "Send the file as the request body itself, not as a form: with curl, --data-binary @file and not -F.");
            }

            switch (upload.Target)
            {
                case CitationImageTarget image:
                    return Results.Ok(await media.AttachBytesAsync(
                        upload.Actor, image.CitationId, await ReadImageAsync(request, ct), upload.Name, upload.FileName, image.RepositoryName, null, ct));
                case SourceFileTarget file:
                    return Results.Ok(await media.AttachToSourceAsync(
                        upload.Actor, file.SourceId, file.HoldingId, request.Body, upload.Name, upload.FileName, ct));
                default:
                    throw new InvalidOperationException($"An upload cannot be stored as {upload.Target.GetType().Name}.");
            }
        }
        catch
        {
            tickets.Return(token, upload);
            throw;
        }
    }

    // The request's body as a citation image's bytes: one byte past the limit is enough to show the image is too large.
    private static async Task<byte[]> ReadImageAsync(HttpRequest request, CancellationToken ct)
    {
        byte[] buffer = new byte[MediaSniffer.MaxBytes + 1];
        int length = await request.Body.ReadAtLeastAsync(buffer, buffer.Length, throwOnEndOfStream: false, ct);
        return buffer.AsSpan(0, length).ToArray();
    }

    private static async Task<IResult> AttachToSourceAsync(
        ClaimsPrincipal user, HttpRequest request, MediaService media, Guid sourceId, Guid? holdingId, string? name, string? fileName, CancellationToken ct)
    {
        SourceFileResult result = await media.AttachToSourceAsync(ActorClaims.ToWebActor(user), sourceId, holdingId, request.Body, name, fileName, ct);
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

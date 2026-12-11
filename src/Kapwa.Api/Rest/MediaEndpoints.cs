using System.Security.Claims;

using Kapwa.Api.Auth;
using Kapwa.Core.Batches;
using Kapwa.Core.Media;
using Kapwa.Core.Reads;
using Kapwa.Core.Services;

using Microsoft.AspNetCore.Mvc;

namespace Kapwa.Api.Rest;

public static class MediaEndpoints
{
    public static IEndpointRouteBuilder MapMedia(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/media/{mediaId:guid}", GetAsync).RequireWebSession();
        app.MapPost("/api/citations/{citationId:guid}/media", AttachAsync).RequireWebWrite();
        app.MapPost("/api/holdings/{holdingId:guid}/media", AttachToHoldingAsync)
            .RequireWebWrite()
            .WithMetadata(new DisableRequestSizeLimitAttribute());
        app.MapPut("/api/media/{mediaId:guid}", UpdateAsync).RequireWebWrite();
        app.MapDelete("/api/media/{mediaId:guid}", RemoveAsync).RequireWebWrite();
        return app;
    }

    public sealed record MediaDetails(string? Caption);

    private static Task<IResult> UpdateAsync(ClaimsPrincipal user, MediaService media, Guid mediaId, MediaDetails details, CancellationToken ct) =>
        RestResults.WriteAsync(async () =>
        {
            await media.UpdateCaptionAsync(ActorClaims.ToWebActor(user), mediaId, details.Caption, ct);
            return Results.NoContent();
        });

    private static Task<IResult> AttachAsync(
        ClaimsPrincipal user, HttpRequest request, MediaService media, Guid citationId, string? caption, Guid? citationHoldingId, string? fileName, CancellationToken ct) =>
        RestResults.WriteAsync(async () =>
        {
            // One byte past the limit is enough to show the image is too large.
            byte[] buffer = new byte[MediaSniffer.MaxBytes + 1];
            int length = await request.Body.ReadAtLeastAsync(buffer, buffer.Length, throwOnEndOfStream: false, ct);
            MediaResult result = await media.AttachBytesAsync(
                ActorClaims.ToWebActor(user), citationId, buffer.AsSpan(0, length).ToArray(), caption, fileName, null, null, null, citationHoldingId, ct);
            return Results.Ok(new { id = result.MediaId, created = result.Created });
        });

    private static Task<IResult> AttachToHoldingAsync(
        ClaimsPrincipal user, HttpRequest request, MediaService media, Guid holdingId, string? fileName, string? caption, CancellationToken ct) =>
        RestResults.WriteAsync(async () =>
        {
            MediaResult result = await media.AttachToHoldingAsync(ActorClaims.ToWebActor(user), holdingId, request.Body, fileName, caption, ct);
            return Results.Ok(new { id = result.MediaId, created = result.Created });
        });

    private static Task<IResult> RemoveAsync(ClaimsPrincipal user, MediaService media, Guid mediaId, CancellationToken ct) =>
        RestResults.WriteAsync(async () =>
        {
            await media.RemoveAsync(ActorClaims.ToWebActor(user), mediaId, ct);
            return Results.NoContent();
        });

    private static async Task<IResult> GetAsync(
        ClaimsPrincipal user, HttpResponse response, MediaService media, Guid mediaId, CancellationToken ct)
    {
        try
        {
            (MediaView view, Stream content) = await media.OpenAsync(ActorClaims.ToWebActor(user), mediaId, ct);
            response.Headers["X-Content-Type-Options"] = "nosniff";
            response.Headers.CacheControl = "private, max-age=3600";
            if (MediaSniffer.IsImage(view.ContentType))
            {
                response.Headers.ContentDisposition = "inline";
                response.Headers.ContentSecurityPolicy = "default-src 'none'";
                return Results.File(content, view.ContentType);
            }

            response.Headers.ContentSecurityPolicy = "default-src 'none'; sandbox allow-downloads";
            return Results.File(content, view.ContentType, view.Untrusted.FileName ?? view.Sha256, enableRangeProcessing: true);
        }
        catch (BatchRejectedException rejected) when (rejected.Code is "media_not_found" or "media_missing")
        {
            return RestResults.NotFound(rejected.Code, rejected.Message);
        }
    }
}

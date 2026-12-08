using System.Security.Claims;

using Kapwa.Api.Auth;
using Kapwa.Core.Batches;
using Kapwa.Core.Media;
using Kapwa.Core.Reads;
using Kapwa.Core.Services;

namespace Kapwa.Api.Rest;

public static class MediaEndpoints
{
    public static IEndpointRouteBuilder MapMedia(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/media/{mediaId:guid}", GetAsync).RequireWebSession();
        app.MapPost("/api/citations/{citationId:guid}/media", AttachAsync).RequireWebWrite();
        return app;
    }

    private static Task<IResult> AttachAsync(
        ClaimsPrincipal user, HttpRequest request, MediaService media, Guid citationId, string? caption, Guid? citationHoldingId, CancellationToken ct) =>
        RestResults.WriteAsync(async () =>
        {
            // One byte past the limit is enough to show the image is too large.
            byte[] buffer = new byte[MediaSniffer.MaxBytes + 1];
            int length = await request.Body.ReadAtLeastAsync(buffer, buffer.Length, throwOnEndOfStream: false, ct);
            MediaResult result = await media.AttachBytesAsync(
                ActorClaims.ToWebActor(user), citationId, buffer.AsSpan(0, length).ToArray(), caption, null, null, null, citationHoldingId, ct);
            return Results.Ok(new { id = result.MediaId, created = result.Created });
        });

    private static async Task<IResult> GetAsync(
        ClaimsPrincipal user, HttpResponse response, MediaService media, Guid mediaId, CancellationToken ct)
    {
        try
        {
            MediaFile file = await media.GetAsync(ActorClaims.ToWebActor(user), mediaId, ct);
            response.Headers["X-Content-Type-Options"] = "nosniff";
            response.Headers.ContentDisposition = "inline";
            response.Headers.CacheControl = "private, max-age=3600";
            response.Headers.ContentSecurityPolicy = "default-src 'none'";
            return Results.File(file.Bytes, file.View.ContentType);
        }
        catch (BatchRejectedException rejected) when (rejected.Code is "media_not_found" or "media_missing")
        {
            return RestResults.NotFound(rejected.Code, rejected.Message);
        }
    }
}
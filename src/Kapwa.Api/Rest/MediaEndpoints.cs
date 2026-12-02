using System.Security.Claims;

using Kapwa.Api.Auth;
using Kapwa.Core.Batches;
using Kapwa.Core.Reads;
using Kapwa.Core.Services;

namespace Kapwa.Api.Rest;

public static class MediaEndpoints
{
    public static IEndpointRouteBuilder MapMedia(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/trees/{treeId:guid}/media/{mediaId:guid}", GetAsync).RequireWebSession();
        return app;
    }

    private static async Task<IResult> GetAsync(
        ClaimsPrincipal user, HttpResponse response, MediaService media, Guid treeId, Guid mediaId, CancellationToken ct)
    {
        try
        {
            MediaFile file = await media.GetAsync(ActorClaims.ToWebActor(user), treeId, mediaId, ct);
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
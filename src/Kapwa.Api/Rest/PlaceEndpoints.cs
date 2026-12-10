using System.Security.Claims;

using Kapwa.Api.Auth;
using Kapwa.Core.Batches;
using Kapwa.Core.Reads;
using Kapwa.Core.Services;

namespace Kapwa.Api.Rest;

public static class PlaceEndpoints
{
    public static IEndpointRouteBuilder MapPlaces(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/places/{placeId:guid}", GetAsync).RequireWebSession();
        app.MapPost("/api/places", CreateAsync).RequireWebWrite();
        app.MapPut("/api/places/{placeId:guid}", UpdateAsync).RequireWebWrite();
        app.MapDelete("/api/places/{placeId:guid}", DeleteAsync).RequireWebWrite();
        app.MapPost("/api/places/{placeId:guid}/merge", MergeAsync).RequireWebWrite();
        app.MapGet("/api/places/match", MatchAsync).RequireWebSession();
        app.MapPost("/api/places/path", CreatePathAsync).RequireWebWrite();
        return app;
    }

    public sealed record PlaceDetails(string Name, Guid? ParentPlaceId = null, IReadOnlyList<string>? AlternativeNames = null);

    // New places to create one inside the next, the first inside the parent given or at the top.
    public sealed record PlacePath(IReadOnlyList<string> Names, Guid? ParentPlaceId = null);

    public sealed record PlaceMerge(Guid IntoPlaceId);

    private static async Task<IResult> GetAsync(ClaimsPrincipal user, PlaceService places, Guid placeId, CancellationToken ct)
    {
        PlacePageView? view = await places.GetAsync(ActorClaims.ToWebActor(user), placeId, ct);
        if (view is not null)
        {
            return Results.Ok(view);
        }

        // Not permanent: a merge may be reverted.
        return await places.MergedIntoAsync(placeId, ct) is { } keptId
            ? Results.Redirect($"/api/places/{keptId}")
            : RestResults.NotFound("place_not_found", "No such place.");
    }

    private static Task<IResult> CreateAsync(ClaimsPrincipal user, PlaceService places, PlaceDetails details, CancellationToken ct) =>
        RestResults.WriteAsync(async () =>
        {
            Guid id = await places.CreateAsync(ActorClaims.ToWebActor(user), details.Name, details.ParentPlaceId, details.AlternativeNames, ct);
            return Results.Ok(new { id });
        });

    private static Task<IResult> UpdateAsync(ClaimsPrincipal user, PlaceService places, Guid placeId, PlaceDetails details, CancellationToken ct) =>
        RestResults.WriteAsync(async () =>
        {
            await places.UpdateAsync(ActorClaims.ToWebActor(user), placeId, details.Name, details.ParentPlaceId, details.AlternativeNames, ct);
            return Results.NoContent();
        });

    private static Task<IResult> DeleteAsync(ClaimsPrincipal user, PlaceService places, Guid placeId, CancellationToken ct) =>
        RestResults.WriteAsync(async () =>
        {
            await places.DeleteAsync(ActorClaims.ToWebActor(user), placeId, ct);
            return Results.NoContent();
        });

    private static Task<IResult> MergeAsync(ClaimsPrincipal user, PlaceService places, Guid placeId, PlaceMerge merge, CancellationToken ct) =>
        RestResults.WriteAsync(async () =>
        {
            await places.MergeAsync(ActorClaims.ToWebActor(user), placeId, merge.IntoPlaceId, ct);
            return Results.NoContent();
        });

    // The ways the typed path in q, most specific name first and separated by commas, reads against the places in the tree.
    private static async Task<IResult> MatchAsync(ClaimsPrincipal user, PlaceService places, string? q, CancellationToken ct)
    {
        try
        {
            return Results.Ok(await places.MatchPathAsync(ActorClaims.ToWebActor(user), q ?? "", ct));
        }
        catch (BatchRejectedException rejected)
        {
            return RestResults.Rejected(rejected);
        }
    }

    private static Task<IResult> CreatePathAsync(ClaimsPrincipal user, PlaceService places, PlacePath path, CancellationToken ct) =>
        RestResults.WriteAsync(async () =>
        {
            Guid id = await places.CreatePathAsync(ActorClaims.ToWebActor(user), path.ParentPlaceId, path.Names ?? [], ct);
            return Results.Ok(new { id });
        });
}

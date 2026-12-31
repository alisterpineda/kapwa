using System.Security.Claims;

using Kapwa.Api.Auth;
using Kapwa.Core.Reads;
using Kapwa.Core.Services;

namespace Kapwa.Api.Rest;

public static class PlaceEndpoints
{
    public static IEndpointRouteBuilder MapPlaces(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/places/{placeId:guid}", GetAsync).RequireTreeRead();
        app.MapGet("/api/places/{placeId:guid}/facts", ListFactsAsync).RequireTreeRead();
        app.MapPost("/api/places", CreateAsync).RequireTreeWrite();
        app.MapPut("/api/places/{placeId:guid}", UpdateAsync).RequireTreeWrite();
        app.MapDelete("/api/places/{placeId:guid}", DeleteAsync).RequireTreeWrite();
        app.MapPost("/api/places/{placeId:guid}/merge", MergeAsync).RequireTreeWrite();
        app.MapGet("/api/places/match", MatchAsync).RequireTreeRead();
        app.MapGet("/api/places/map", MapAsync).RequireTreeRead();
        app.MapPost("/api/places/path", CreatePathAsync).RequireTreeWrite();
        return app;
    }

    public sealed record PlaceDetails(
        string Name, Guid? ParentPlaceId = null, IReadOnlyList<string>? AlternativeNames = null, string? Notes = null, decimal? Latitude = null, decimal? Longitude = null);

    // New places to create one inside the next, the first inside the parent given or at the top.
    public sealed record PlacePath(IReadOnlyList<string> Names, Guid? ParentPlaceId = null);

    public sealed record PlaceMerge(Guid IntoPlaceId);

    private static async Task<IResult> GetAsync(ClaimsPrincipal user, PlaceService places, Guid placeId, CancellationToken ct)
    {
        PlacePageView? view = await places.GetPageAsync(ActorClaims.ToReadActor(user), placeId, ct);
        if (view is not null)
        {
            return Results.Ok(view);
        }

        // Not permanent: a merge may be reverted.
        return await places.MergedIntoAsync(placeId, ct) is { } keptId
            ? Results.Redirect($"/api/places/{keptId}")
            : RestResults.NotFound("place_not_found", "No such place.");
    }

    private static async Task<IResult> ListFactsAsync(ClaimsPrincipal user, PlaceFactsService facts, PlaceService places, Guid placeId, HttpRequest request, CancellationToken ct)
    {
        PlaceFactsResult? result = await facts.ListAsync(ActorClaims.ToReadActor(user), placeId, PlaceFactsQuery.Parse(ListParameters.Of(request)), ct);
        if (result is not null)
        {
            return Results.Ok(result);
        }

        // Not permanent: a merge may be reverted.
        return await places.MergedIntoAsync(placeId, ct) is { } keptId
            ? Results.Redirect($"/api/places/{keptId}/facts{request.QueryString}")
            : RestResults.NotFound("place_not_found", "No such place.");
    }

    private static async Task<IResult> CreateAsync(ClaimsPrincipal user, PlaceService places, PlaceDetails details, CancellationToken ct)
    {
        CreatePlaceResult created = await places.CreateAsync(
            ActorClaims.ToWebActor(user), new NewPlace(details.Name, details.ParentPlaceId, details.AlternativeNames, details.Notes, details.Latitude, details.Longitude), ct);
        return Results.Ok(new { id = created.PlaceId });
    }

    private static async Task<IResult> UpdateAsync(ClaimsPrincipal user, PlaceService places, Guid placeId, PlaceDetails details, CancellationToken ct)
    {
        await places.UpdateAsync(ActorClaims.ToWebActor(user), placeId, details.Name, details.ParentPlaceId, details.AlternativeNames, details.Notes, details.Latitude, details.Longitude, ct);
        return Results.NoContent();
    }

    private static async Task<IResult> DeleteAsync(ClaimsPrincipal user, PlaceService places, Guid placeId, CancellationToken ct)
    {
        await places.DeleteAsync(ActorClaims.ToWebActor(user), placeId, ct);
        return Results.NoContent();
    }

    private static async Task<IResult> MergeAsync(ClaimsPrincipal user, PlaceService places, Guid placeId, PlaceMerge merge, CancellationToken ct)
    {
        await places.MergeAsync(ActorClaims.ToWebActor(user), placeId, merge.IntoPlaceId, ct);
        return Results.NoContent();
    }

    // The ways the typed path in q, most specific name first and separated by commas, reads against the places in the tree.
    private static async Task<IResult> MatchAsync(ClaimsPrincipal user, PlaceService places, string? q, CancellationToken ct)
    {
        return Results.Ok(await places.MatchPathAsync(ActorClaims.ToReadActor(user), q ?? "", ct));
    }

    // The places to draw on a map of the whole tree, with how many of the facts the query keeps are at each.
    private static async Task<IResult> MapAsync(ClaimsPrincipal user, PlaceMapService map, HttpRequest request, CancellationToken ct)
    {
        return Results.Ok(await map.GetAsync(ActorClaims.ToReadActor(user), PlaceMapQuery.Parse(ListParameters.Of(request)), ct));
    }

    private static async Task<IResult> CreatePathAsync(ClaimsPrincipal user, PlaceService places, PlacePath path, CancellationToken ct)
    {
        CreatePlaceResult created = await places.CreatePathAsync(ActorClaims.ToWebActor(user), path.ParentPlaceId, path.Names ?? [], ct);
        return Results.Ok(new { id = created.PlaceId });
    }
}

using System.Security.Claims;

using Kapwa.Api.Auth;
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
        return app;
    }

    public sealed record PlaceDetails(string Name, Guid? ParentPlaceId = null);

    private static async Task<IResult> GetAsync(ClaimsPrincipal user, PlaceService places, Guid placeId, CancellationToken ct)
    {
        PlacePageView? view = await places.GetAsync(ActorClaims.ToWebActor(user), placeId, ct);
        return view is null ? RestResults.NotFound("place_not_found", "No such place.") : Results.Ok(view);
    }

    private static Task<IResult> CreateAsync(ClaimsPrincipal user, PlaceService places, PlaceDetails details, CancellationToken ct) =>
        RestResults.WriteAsync(async () =>
        {
            Guid id = await places.CreateAsync(ActorClaims.ToWebActor(user), details.Name, details.ParentPlaceId, ct);
            return Results.Ok(new { id });
        });

    private static Task<IResult> UpdateAsync(ClaimsPrincipal user, PlaceService places, Guid placeId, PlaceDetails details, CancellationToken ct) =>
        RestResults.WriteAsync(async () =>
        {
            await places.UpdateAsync(ActorClaims.ToWebActor(user), placeId, details.Name, details.ParentPlaceId, ct);
            return Results.NoContent();
        });
}

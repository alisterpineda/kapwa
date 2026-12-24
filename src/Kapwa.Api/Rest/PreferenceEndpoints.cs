using System.Security.Claims;

using Kapwa.Api.Auth;
using Kapwa.Core.Services;

namespace Kapwa.Api.Rest;

// A signed-in user's own preferences. Both need a session, and read access to the tree, since a preference can name a person.
public static class PreferenceEndpoints
{
    public static IEndpointRouteBuilder MapPreferences(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/preferences", GetAsync)
            .RequireTreeRead()
            .RequireAuthorization(AuthEndpoints.WebSessionPolicy);
        app.MapPut("/api/preferences/self", SetSelfAsync)
            .RequireTreeRead()
            .RequireAuthorization(AuthEndpoints.WebSessionPolicy)
            .WithMetadata(new WebWriteMetadata());
        return app;
    }

    // The person the user is, or null to choose nobody.
    public sealed record SelfDetails(Guid? PersonId);

    private static async Task<IResult> GetAsync(ClaimsPrincipal user, PreferencesService preferences, CancellationToken ct) =>
        Results.Ok(await preferences.GetAsync(ActorClaims.ToReadActor(user), ct));

    private static async Task<IResult> SetSelfAsync(ClaimsPrincipal user, PreferencesService preferences, SelfDetails details, CancellationToken ct)
    {
        await preferences.SetSelfAsync(ActorClaims.ToWebActor(user), details.PersonId, ct);
        return Results.NoContent();
    }
}

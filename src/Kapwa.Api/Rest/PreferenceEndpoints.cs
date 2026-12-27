using System.Security.Claims;

using Kapwa.Api.Auth;
using Kapwa.Core.Services;

namespace Kapwa.Api.Rest;

// The preferences of whoever is signed in. All need a session, and read access to the tree, since a preference can name a
// person. Only an account's are stored, so only an account can set one.
public static class PreferenceEndpoints
{
    public static IEndpointRouteBuilder MapPreferences(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/preferences", GetAsync)
            .RequireTreeRead()
            .RequireAuthorization(AuthEndpoints.WebSessionPolicy);
        app.MapPut("/api/preferences/self", SetSelfAsync)
            .RequireTreeRead()
            .RequireAuthorization(AuthEndpoints.AccountSessionPolicy)
            .WithMetadata(new WebWriteMetadata());
        app.MapPost("/api/preferences/self/close-home-card", CloseHomeCardAsync)
            .RequireTreeRead()
            .RequireAuthorization(AuthEndpoints.AccountSessionPolicy)
            .WithMetadata(new WebWriteMetadata());
        return app;
    }

    // The person the user is, or null to choose nobody.
    public sealed record SelfDetails(Guid? PersonId);

    // The person the caller says they are. An account's choice is the one stored, whatever is sent. A shared password's
    // session has no user to store one for, so its browser keeps the choice and sends it. It is read as text, so that a
    // damaged value in a browser counts as none and refuses nothing.
    internal static Task<Guid?> SelfPersonIdAsync(
        ClaimsPrincipal user, string? sentPersonId, PreferencesService preferences, CancellationToken ct) =>
        ActorClaims.SharedPasswordIdOf(user) is null
            ? preferences.SelfPersonIdAsync(ActorClaims.ToWebActor(user).UserId, ct)
            : preferences.LivePersonIdAsync(Guid.TryParse(sentPersonId, out Guid sent) ? sent : null, ct);

    private static async Task<IResult> GetAsync(
        ClaimsPrincipal user, string? personId, PreferencesService preferences, CancellationToken ct)
    {
        Guid? self = await SelfPersonIdAsync(user, personId, preferences, ct);
        return Results.Ok(await preferences.GetAsync(ActorClaims.ToReadActor(user), self, ct));
    }

    private static async Task<IResult> SetSelfAsync(ClaimsPrincipal user, PreferencesService preferences, SelfDetails details, CancellationToken ct)
    {
        await preferences.SetSelfAsync(ActorClaims.ToWebActor(user), details.PersonId, ct);
        return Results.NoContent();
    }

    private static async Task<IResult> CloseHomeCardAsync(ClaimsPrincipal user, PreferencesService preferences, CancellationToken ct)
    {
        await preferences.CloseHomeCardAsync(ActorClaims.ToWebActor(user), ct);
        return Results.NoContent();
    }
}

using System.Security.Claims;

using Kapwa.Api.Auth;
using Kapwa.Core.Reads;
using Kapwa.Core.Services;
using Kapwa.Core.Settings;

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
        app.MapGet("/api/preferences/home", GetHomeLayoutAsync)
            .RequireTreeRead()
            .RequireAuthorization(AuthEndpoints.WebSessionPolicy);
        app.MapPut("/api/preferences/home", SetHomeLayoutAsync)
            .RequireTreeRead()
            .RequireAuthorization(AuthEndpoints.AccountSessionPolicy)
            .WithMetadata(new WebWriteMetadata());
        app.MapGet("/api/preferences/recent", GetRecentAsync)
            .RequireTreeRead()
            .RequireAuthorization(AuthEndpoints.WebSessionPolicy);
        app.MapPost("/api/preferences/recent", OpenRecordAsync)
            .RequireTreeRead()
            .RequireAuthorization(AuthEndpoints.AccountSessionPolicy)
            .WithMetadata(new WebWriteMetadata());
        app.MapGet("/api/preferences/pins", GetPinsAsync)
            .RequireTreeRead()
            .RequireAuthorization(AuthEndpoints.WebSessionPolicy);
        app.MapPut("/api/preferences/pins/{type}/{id:guid}", PinAsync)
            .RequireTreeRead()
            .RequireAuthorization(AuthEndpoints.AccountSessionPolicy)
            .WithMetadata(new WebWriteMetadata());
        app.MapDelete("/api/preferences/pins/{type}/{id:guid}", UnpinAsync)
            .RequireTreeRead()
            .RequireAuthorization(AuthEndpoints.AccountSessionPolicy)
            .WithMetadata(new WebWriteMetadata());
        return app;
    }

    // The person the user is, or null to choose nobody.
    public sealed record SelfDetails(Guid? PersonId);

    // A record the user opened: its type, such as person, and its ID.
    public sealed record OpenedDetails(string? Type, Guid Id);

    // Records in the order they are to be listed.
    public sealed record RecordsDetails<T>(IReadOnlyList<T> Records);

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

    // A shared password's session has no layout here: its browser keeps it.
    private static async Task<IResult> GetHomeLayoutAsync(ClaimsPrincipal user, PreferencesService preferences, CancellationToken ct) =>
        Results.Ok(ActorClaims.SharedPasswordIdOf(user) is null
            ? await preferences.HomeLayoutAsync(ActorClaims.ToWebActor(user), ct)
            : new HomePreferences());

    private static async Task<IResult> SetHomeLayoutAsync(
        ClaimsPrincipal user, PreferencesService preferences, HomePreferences layout, CancellationToken ct)
    {
        await preferences.SetHomeLayoutAsync(ActorClaims.ToWebActor(user), layout, ct);
        return Results.NoContent();
    }

    // A shared password's session has no opened records here, and no pins below: its browser keeps them.
    private static async Task<IResult> GetRecentAsync(ClaimsPrincipal user, KeptRecordsService records, CancellationToken ct) =>
        Results.Ok(new RecordsDetails<OpenedRecordView>(ActorClaims.SharedPasswordIdOf(user) is null
            ? await records.RecentAsync(ActorClaims.ToReadActor(user), ct)
            : []));

    private static async Task<IResult> OpenRecordAsync(
        ClaimsPrincipal user, KeptRecordsService records, OpenedDetails details, CancellationToken ct)
    {
        await records.OpenAsync(ActorClaims.ToReadActor(user), details.Type, details.Id, ct);
        return Results.NoContent();
    }

    private static async Task<IResult> GetPinsAsync(ClaimsPrincipal user, KeptRecordsService records, CancellationToken ct) =>
        Results.Ok(new RecordsDetails<NamedRecordView>(ActorClaims.SharedPasswordIdOf(user) is null
            ? await records.PinsAsync(ActorClaims.ToReadActor(user), ct)
            : []));

    private static async Task<IResult> PinAsync(
        ClaimsPrincipal user, string type, Guid id, KeptRecordsService records, CancellationToken ct)
    {
        await records.PinAsync(ActorClaims.ToReadActor(user), type, id, ct);
        return Results.NoContent();
    }

    private static async Task<IResult> UnpinAsync(
        ClaimsPrincipal user, string type, Guid id, KeptRecordsService records, CancellationToken ct)
    {
        await records.UnpinAsync(ActorClaims.ToReadActor(user), type, id, ct);
        return Results.NoContent();
    }
}

using System.Security.Claims;

using Kapwa.Api.Auth;
using Kapwa.Core.Reads;
using Kapwa.Core.Services;

namespace Kapwa.Api.Rest;

// What the home page's widgets read, and the starting person an admin chooses for it.
public static class HomeEndpoints
{
    public static IEndpointRouteBuilder MapHome(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/admin/home", GetAdminAsync).RequireAdmin();
        app.MapPut("/api/admin/home", SetAdminAsync).RequireAdmin().WithMetadata(new WebWriteMetadata());
        app.MapGet("/api/home/family", GetFamilyAsync).RequireTreeRead();
        app.MapGet("/api/home/on-this-day", GetOnThisDayAsync).RequireTreeRead();
        app.MapGet("/api/home/someone", GetSomeoneAsync).RequireTreeRead();
        app.MapGet("/api/home/records", GetRecordsAsync)
            .RequireTreeRead()
            .RequireAuthorization(AuthEndpoints.WebSessionPolicy);
        return app;
    }

    // The starting person, or null while there is none.
    public sealed record AdminHomeDetails(RelatedPersonView? StartingPerson);

    // The person to start from, or null to start from nobody.
    public sealed record StartingPersonDetails(Guid? PersonId);

    // The person to meet, or null when there is nobody.
    public sealed record SomeoneDetails(Guid? PersonId);

    private static async Task<IResult> GetAdminAsync(HomeService home, CancellationToken ct) =>
        Results.Ok(new AdminHomeDetails(await home.StartingPersonAsync(ct)));

    private static async Task<IResult> SetAdminAsync(ClaimsPrincipal user, HomeService home, StartingPersonDetails details, CancellationToken ct)
    {
        await home.SetStartingPersonAsync(ActorClaims.ToWebActor(user), details.PersonId, ct);
        return Results.NoContent();
    }

    // The person the caller says they are; someone with no session says nobody.
    private static async Task<Guid?> SelfPersonIdAsync(
        ClaimsPrincipal user, string? sentPersonId, PreferencesService preferences, CancellationToken ct) =>
        user.Identity?.IsAuthenticated == true ? await PreferenceEndpoints.SelfPersonIdAsync(user, sentPersonId, preferences, ct) : null;

    private static async Task<IResult> GetFamilyAsync(
        ClaimsPrincipal user, string? personId, HomeService home, PreferencesService preferences, CancellationToken ct)
    {
        Guid? self = await SelfPersonIdAsync(user, personId, preferences, ct);
        return Results.Ok(await home.FamilyAsync(ActorClaims.ToReadActor(user), self, ct));
    }

    // The date is the reader's own, which the page sends.
    private static async Task<IResult> GetOnThisDayAsync(ClaimsPrincipal user, string? date, HomeService home, CancellationToken ct) =>
        Results.Ok(await home.OnThisDayAsync(ActorClaims.ToReadActor(user), date, ct));

    // The date is the reader's own, as for the events of the day.
    private static async Task<IResult> GetSomeoneAsync(
        ClaimsPrincipal user, string? date, string? personId, HomeService home, PreferencesService preferences, CancellationToken ct)
    {
        Guid? self = await SelfPersonIdAsync(user, personId, preferences, ct);
        return Results.Ok(new SomeoneDetails(await home.SomeoneToMeetAsync(ActorClaims.ToReadActor(user), date, self, ct)));
    }

    // What the records a browser holds are called, for a shared password's session, which has nothing kept here.
    private static async Task<IResult> GetRecordsAsync(
        ClaimsPrincipal user, string[]? record, KeptRecordsService records, CancellationToken ct) =>
        Results.Ok(new PreferenceEndpoints.RecordsDetails<AskedRecordView>(
            await records.NamesAsync(ActorClaims.ToReadActor(user), record ?? [], ct)));
}

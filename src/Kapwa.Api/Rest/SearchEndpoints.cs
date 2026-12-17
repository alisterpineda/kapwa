using System.Security.Claims;

using Kapwa.Api.Auth;
using Kapwa.Core.Reads;
using Kapwa.Core.Services;

namespace Kapwa.Api.Rest;

public static class SearchEndpoints
{
    private const int DefaultLimit = 20;

    public static IEndpointRouteBuilder MapSearch(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/search", SearchAsync).RequireTreeRead();
        app.MapGet("/api/search/all", SearchAllAsync).RequireTreeRead();
        app.MapGet("/api/citations", CitationsAsync).RequireTreeRead();
        app.MapGet("/api/persons", RecentPersonsAsync).RequireTreeRead();
        app.MapGet("/api/persons/list", ListPersonsAsync).RequireTreeRead();
        app.MapGet("/api/persons/list/surnames", ListSurnamesAsync).RequireTreeRead();
        app.MapGet("/api/places", RecentPlacesAsync).RequireTreeRead();
        app.MapGet("/api/sources", RecentSourcesAsync).RequireTreeRead();
        app.MapGet("/api/repositories", RecentRepositoriesAsync).RequireTreeRead();
        app.MapGet("/api/files", RecentFilesAsync).RequireTreeRead();
        return app;
    }

    // The newest citations, or with q the newest citations whose source title or one of whose names contains it; with
    // personId, only those with a name linked to that person.
    private static async Task<IResult> CitationsAsync(ClaimsPrincipal user, BrowseService browse, string? q, int? limit, Guid? personId, CancellationToken ct) =>
        Results.Ok(await browse.CitationsAsync(ActorClaims.ToReadActor(user), q, limit ?? DefaultLimit, ct, personId));

    // The persons added last.
    private static async Task<IResult> RecentPersonsAsync(ClaimsPrincipal user, BrowseService browse, int? limit, CancellationToken ct) =>
        Results.Ok(await browse.RecentPersonsAsync(ActorClaims.ToReadActor(user), limit ?? DefaultLimit, ct));

    // The people list: searched, filtered, sorted and paged as PersonListQuery.Parse reads the address.
    private static async Task<IResult> ListPersonsAsync(ClaimsPrincipal user, PersonListService people, HttpRequest request, CancellationToken ct) =>
        Results.Ok(await people.ListAsync(ActorClaims.ToReadActor(user), PersonListQuery.Parse(Parameters(request)), ct));

    // The surnames a surname filter on the people list can pick from, under the list's other filters, narrowed by find.
    private static async Task<IResult> ListSurnamesAsync(ClaimsPrincipal user, PersonListService people, HttpRequest request, CancellationToken ct)
    {
        Dictionary<string, string[]> parameters = Parameters(request);
        return Results.Ok(await people.SurnamesAsync(
            ActorClaims.ToReadActor(user), PersonListQuery.Parse(parameters), PersonListQuery.ParseFind(parameters), ct));
    }

    private static Dictionary<string, string[]> Parameters(HttpRequest request) =>
        request.Query.ToDictionary(p => p.Key, p => p.Value.OfType<string>().ToArray());

    // The places added last.
    private static async Task<IResult> RecentPlacesAsync(ClaimsPrincipal user, BrowseService browse, int? limit, CancellationToken ct) =>
        Results.Ok(await browse.RecentPlacesAsync(ActorClaims.ToReadActor(user), limit ?? DefaultLimit, ct));

    // The sources added last.
    private static async Task<IResult> RecentSourcesAsync(ClaimsPrincipal user, BrowseService browse, int? limit, CancellationToken ct) =>
        Results.Ok(await browse.RecentSourcesAsync(ActorClaims.ToReadActor(user), limit ?? DefaultLimit, ct));

    // The repositories added last.
    private static async Task<IResult> RecentRepositoriesAsync(ClaimsPrincipal user, BrowseService browse, int? limit, CancellationToken ct) =>
        Results.Ok(await browse.RecentRepositoriesAsync(ActorClaims.ToReadActor(user), limit ?? DefaultLimit, ct));

    // The holding files uploaded last.
    private static async Task<IResult> RecentFilesAsync(ClaimsPrincipal user, BrowseService browse, int? limit, CancellationToken ct) =>
        Results.Ok(await browse.RecentFilesAsync(ActorClaims.ToReadActor(user), limit ?? DefaultLimit, ct));

    private static async Task<IResult> SearchAsync(ClaimsPrincipal user, SearchService search, string? q, string? kind, int? limit, CancellationToken ct) =>
        Results.Ok(await search.SearchAsync(ActorClaims.ToReadActor(user), kind ?? "person", q ?? "", limit ?? DefaultLimit, ct));

    // What a text finds in every kind, each kind's group as its own search or list answers it.
    private static async Task<IResult> SearchAllAsync(ClaimsPrincipal user, SearchService search, string? q, int? limit, CancellationToken ct) =>
        Results.Ok(await search.SearchAllAsync(ActorClaims.ToReadActor(user), q ?? "", limit ?? DefaultLimit, ct));
}
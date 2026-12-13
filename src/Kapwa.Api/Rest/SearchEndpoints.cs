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
        app.MapGet("/api/search", SearchAsync).RequireWebSession();
        app.MapGet("/api/search/all", SearchAllAsync).RequireWebSession();
        app.MapGet("/api/citations", CitationsAsync).RequireWebSession();
        app.MapGet("/api/persons", RecentPersonsAsync).RequireWebSession();
        app.MapGet("/api/places", RecentPlacesAsync).RequireWebSession();
        app.MapGet("/api/sources", RecentSourcesAsync).RequireWebSession();
        app.MapGet("/api/repositories", RecentRepositoriesAsync).RequireWebSession();
        app.MapGet("/api/files", RecentFilesAsync).RequireWebSession();
        return app;
    }

    // The newest citations, or with q the newest citations whose source title or one of whose names contains it; with
    // personId, only those with a name linked to that person.
    private static async Task<IResult> CitationsAsync(ClaimsPrincipal user, BrowseService browse, string? q, int? limit, Guid? personId, CancellationToken ct) =>
        Results.Ok(await browse.CitationsAsync(ActorClaims.ToWebActor(user), q, limit ?? DefaultLimit, ct, personId));

    // The persons added last.
    private static async Task<IResult> RecentPersonsAsync(ClaimsPrincipal user, BrowseService browse, int? limit, CancellationToken ct) =>
        Results.Ok(await browse.RecentPersonsAsync(ActorClaims.ToWebActor(user), limit ?? DefaultLimit, ct));

    // The places added last.
    private static async Task<IResult> RecentPlacesAsync(ClaimsPrincipal user, BrowseService browse, int? limit, CancellationToken ct) =>
        Results.Ok(await browse.RecentPlacesAsync(ActorClaims.ToWebActor(user), limit ?? DefaultLimit, ct));

    // The sources added last.
    private static async Task<IResult> RecentSourcesAsync(ClaimsPrincipal user, BrowseService browse, int? limit, CancellationToken ct) =>
        Results.Ok(await browse.RecentSourcesAsync(ActorClaims.ToWebActor(user), limit ?? DefaultLimit, ct));

    // The repositories added last.
    private static async Task<IResult> RecentRepositoriesAsync(ClaimsPrincipal user, BrowseService browse, int? limit, CancellationToken ct) =>
        Results.Ok(await browse.RecentRepositoriesAsync(ActorClaims.ToWebActor(user), limit ?? DefaultLimit, ct));

    // The holding files uploaded last.
    private static async Task<IResult> RecentFilesAsync(ClaimsPrincipal user, BrowseService browse, int? limit, CancellationToken ct) =>
        Results.Ok(await browse.RecentFilesAsync(ActorClaims.ToWebActor(user), limit ?? DefaultLimit, ct));

    private static async Task<IResult> SearchAsync(ClaimsPrincipal user, SearchService search, string? q, string? kind, int? limit, CancellationToken ct) =>
        Results.Ok(await search.SearchAsync(ActorClaims.ToWebActor(user), kind ?? "person", q ?? "", limit ?? DefaultLimit, ct));

    // What a text finds in every kind, each kind's group as its own search or list answers it.
    private static async Task<IResult> SearchAllAsync(ClaimsPrincipal user, SearchService search, string? q, int? limit, CancellationToken ct) =>
        Results.Ok(await search.SearchAllAsync(ActorClaims.ToWebActor(user), q ?? "", limit ?? DefaultLimit, ct));
}
using System.Security.Claims;

using Kapwa.Api.Auth;
using Kapwa.Core.Batches;
using Kapwa.Core.Reads;
using Kapwa.Core.Services;

namespace Kapwa.Api.Rest;

public static class SearchEndpoints
{
    private const int DefaultLimit = 20;

    public static IEndpointRouteBuilder MapSearch(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/search", SearchAsync).RequireWebSession();
        app.MapGet("/api/citations", EntriesAsync).RequireWebSession();
        app.MapGet("/api/persons", RecentPersonsAsync).RequireWebSession();
        return app;
    }

    // The newest entries, or with q the newest entries whose source title or one of whose names contains it.
    private static async Task<IResult> EntriesAsync(ClaimsPrincipal user, BrowseService browse, string? q, int? limit, CancellationToken ct)
    {
        try
        {
            return Results.Ok(await browse.EntriesAsync(ActorClaims.ToWebActor(user), q, limit ?? DefaultLimit, ct));
        }
        catch (BatchRejectedException rejected)
        {
            return RestResults.Rejected(rejected);
        }
    }

    // The persons added last.
    private static async Task<IResult> RecentPersonsAsync(ClaimsPrincipal user, BrowseService browse, int? limit, CancellationToken ct)
    {
        try
        {
            return Results.Ok(await browse.RecentPersonsAsync(ActorClaims.ToWebActor(user), limit ?? DefaultLimit, ct));
        }
        catch (BatchRejectedException rejected)
        {
            return RestResults.Rejected(rejected);
        }
    }

    private static async Task<IResult> SearchAsync(ClaimsPrincipal user, SearchService search, string? q, string? kind, int? limit, CancellationToken ct)
    {
        try
        {
            SearchResult result = await search.SearchAsync(ActorClaims.ToWebActor(user), kind ?? "person", q ?? "", limit ?? DefaultLimit, ct);
            return Results.Ok(result);
        }
        catch (BatchRejectedException rejected)
        {
            return RestResults.Rejected(rejected);
        }
    }
}
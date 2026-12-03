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
        return app;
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
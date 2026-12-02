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
        app.MapGet("/api/trees/{treeId:guid}/search", SearchAsync).RequireWebSession();
        return app;
    }

    private static async Task<IResult> SearchAsync(ClaimsPrincipal user, SearchService search, Guid treeId, string? q, int? limit, CancellationToken ct)
    {
        try
        {
            SearchResult? result = await search.SearchAsync(ActorClaims.ToWebActor(user), treeId, "person", q ?? "", limit ?? DefaultLimit, ct);
            return result is null ? RestResults.NotFound("tree_not_found", "No such tree.") : Results.Ok(result);
        }
        catch (BatchRejectedException rejected)
        {
            return RestResults.Rejected(rejected);
        }
    }
}
using System.Security.Claims;

using Kapwa.Api.Auth;
using Kapwa.Core.Services;

namespace Kapwa.Api.Rest;

public static class TreeEndpoints
{
    public static IEndpointRouteBuilder MapTrees(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/trees", ListAsync).RequireWebSession();
        return app;
    }

    private static async Task<IResult> ListAsync(ClaimsPrincipal user, TreeService trees, CancellationToken ct) =>
        Results.Ok(await trees.ListAsync(ActorClaims.ToWebActor(user), ct));
}
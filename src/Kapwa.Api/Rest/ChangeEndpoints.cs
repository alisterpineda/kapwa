using System.Security.Claims;

using Kapwa.Api.Auth;
using Kapwa.Core.Reads;
using Kapwa.Core.Services;

namespace Kapwa.Api.Rest;

public static class ChangeEndpoints
{
    public static IEndpointRouteBuilder MapChanges(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/changes", LatestAsync).RequireTreeReadAll();
        return app;
    }

    // The newest saves of tree records, newest first.
    public sealed record ChangesDetails(IReadOnlyList<ChangeView> Changes);

    private static async Task<IResult> LatestAsync(ClaimsPrincipal user, ChangesService changes, CancellationToken ct, int limit = 4) =>
        Results.Ok(new ChangesDetails(await changes.LatestAsync(ActorClaims.ToReadActor(user), limit, ct)));
}

using System.Security.Claims;

using Kapwa.Api.Auth;
using Kapwa.Core.Services;

namespace Kapwa.Api.Rest;

public static class IssueEndpoints
{
    public static IEndpointRouteBuilder MapIssues(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/issues", ListAsync).RequireTreeWriterRead();
        return app;
    }

    private static async Task<IResult> ListAsync(ClaimsPrincipal user, IssueService issues, HttpRequest request, CancellationToken ct) =>
        Results.Ok(await issues.ListAsync(ActorClaims.ToReadActor(user), IssueListQuery.Parse(ListParameters.Of(request)), ct));
}

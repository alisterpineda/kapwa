using System.Security.Claims;

using Kapwa.Api.Auth;
using Kapwa.Core.Reads;
using Kapwa.Core.Services;

namespace Kapwa.Api.Rest;

public static class CitationEndpoints
{
    public static IEndpointRouteBuilder MapCitations(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/trees/{treeId:guid}/citations/{citationId:guid}", GetAsync).RequireWebSession();
        return app;
    }

    private static async Task<IResult> GetAsync(ClaimsPrincipal user, CitationService citations, Guid treeId, Guid citationId, CancellationToken ct)
    {
        CitationView? view = await citations.GetAsync(ActorClaims.ToWebActor(user), treeId, citationId, ct);
        return view is null ? RestResults.NotFound("citation_not_found", "No such citation.") : Results.Ok(view);
    }
}
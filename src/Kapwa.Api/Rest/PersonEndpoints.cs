using System.Security.Claims;

using Kapwa.Api.Auth;
using Kapwa.Core.Reads;
using Kapwa.Core.Services;

namespace Kapwa.Api.Rest;

public static class PersonEndpoints
{
    public static IEndpointRouteBuilder MapPersons(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/trees/{treeId:guid}/persons/{personId:guid}", GetAsync).RequireWebSession();
        app.MapGet("/api/trees/{treeId:guid}/persons/{personId:guid}/pedigree", GetPedigreeAsync).RequireWebSession();
        return app;
    }

    private static async Task<IResult> GetAsync(ClaimsPrincipal user, PersonService persons, Guid treeId, Guid personId, CancellationToken ct)
    {
        PersonView? view = await persons.GetAsync(ActorClaims.ToWebActor(user), treeId, personId, ct);
        return view is null ? RestResults.NotFound("person_not_found", "No such person.") : Results.Ok(view);
    }

    private static async Task<IResult> GetPedigreeAsync(ClaimsPrincipal user, PedigreeService pedigrees, Guid treeId, Guid personId, CancellationToken ct)
    {
        PedigreeView? view = await pedigrees.GetAsync(ActorClaims.ToWebActor(user), treeId, personId, ct);
        return view is null ? RestResults.NotFound("person_not_found", "No such person.") : Results.Ok(view);
    }
}
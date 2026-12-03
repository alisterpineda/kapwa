using System.Security.Claims;

using Kapwa.Api.Auth;
using Kapwa.Core.Conclusions;
using Kapwa.Core.Reads;
using Kapwa.Core.Services;

namespace Kapwa.Api.Rest;

public static class PersonEndpoints
{
    public static IEndpointRouteBuilder MapPersons(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/persons/{personId:guid}", GetAsync).RequireWebSession();
        app.MapGet("/api/persons/{personId:guid}/pedigree", GetPedigreeAsync).RequireWebSession();
        app.MapPost("/api/persons", CreateAsync).RequireWebWrite();
        return app;
    }

    private static Task<IResult> CreateAsync(ClaimsPrincipal user, ConclusionService conclusions, NewPerson person, CancellationToken ct) =>
        RestResults.WriteAsync(async () =>
        {
            CreateConclusionResult created = await conclusions.CreateAsync(
                ActorClaims.ToWebActor(user), new NewConclusion("person", Person: person), null, ct);
            return Results.Ok(new { id = created.Id });
        });

    private static async Task<IResult> GetAsync(ClaimsPrincipal user, PersonService persons, Guid personId, CancellationToken ct)
    {
        PersonView? view = await persons.GetAsync(ActorClaims.ToWebActor(user), personId, ct);
        return view is null ? RestResults.NotFound("person_not_found", "No such person.") : Results.Ok(view);
    }

    private static async Task<IResult> GetPedigreeAsync(ClaimsPrincipal user, PedigreeService pedigrees, Guid personId, CancellationToken ct)
    {
        PedigreeView? view = await pedigrees.GetAsync(ActorClaims.ToWebActor(user), personId, ct);
        return view is null ? RestResults.NotFound("person_not_found", "No such person.") : Results.Ok(view);
    }
}
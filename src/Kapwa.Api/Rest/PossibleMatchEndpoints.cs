using System.Security.Claims;

using Kapwa.Api.Auth;
using Kapwa.Core.Reads;
using Kapwa.Core.Services;

namespace Kapwa.Api.Rest;

public static class PossibleMatchEndpoints
{
    public static IEndpointRouteBuilder MapPossibleMatches(this IEndpointRouteBuilder app)
    {
        app.MapPost("/api/persons/{personId:guid}/possible-matches", CreateAsync).RequireTreeWrite();
        app.MapPut("/api/possible-matches/{possibleMatchId:guid}", UpdateAsync).RequireTreeWrite();
        app.MapDelete("/api/possible-matches/{possibleMatchId:guid}", DeleteAsync).RequireTreeWrite();
        return app;
    }

    // Whom the person in the route may be, with the status and the notes.
    public sealed record NewPersonPossibleMatch(Guid OtherPersonId, string? Status = null, string? Notes = null);

    private static async Task<IResult> CreateAsync(ClaimsPrincipal user, PossibleMatchService matches, Guid personId, NewPersonPossibleMatch match, CancellationToken ct)
    {
        CreatePossibleMatchResult created = await matches.CreateAsync(
            ActorClaims.ToWebActor(user), new NewPossibleMatch(personId, match.OtherPersonId, match.Status, match.Notes), ct);
        return Results.Ok(new { id = created.PossibleMatchId });
    }

    private static async Task<IResult> UpdateAsync(ClaimsPrincipal user, PossibleMatchService matches, Guid possibleMatchId, PossibleMatchEdit edit, CancellationToken ct)
    {
        await matches.UpdateAsync(ActorClaims.ToWebActor(user), possibleMatchId, edit, ct);
        return Results.NoContent();
    }

    private static async Task<IResult> DeleteAsync(ClaimsPrincipal user, PossibleMatchService matches, Guid possibleMatchId, CancellationToken ct)
    {
        await matches.DeleteAsync(ActorClaims.ToWebActor(user), possibleMatchId, ct);
        return Results.NoContent();
    }
}

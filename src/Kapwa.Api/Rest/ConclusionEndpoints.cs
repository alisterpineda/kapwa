using System.Security.Claims;

using Kapwa.Api.Auth;
using Kapwa.Core.Services;

namespace Kapwa.Api.Rest;

public static class ConclusionEndpoints
{
    public static IEndpointRouteBuilder MapConclusions(this IEndpointRouteBuilder app)
    {
        app.MapPut("/api/facts/{factId:guid}", UpdateFactAsync).RequireTreeWrite();
        app.MapDelete("/api/facts/{factId:guid}", DeleteFactAsync).RequireTreeWrite();
        app.MapPut("/api/relationships/{relationshipId:guid}", UpdateRelationshipAsync).RequireTreeWrite();
        app.MapDelete("/api/relationships/{relationshipId:guid}", DeleteRelationshipAsync).RequireTreeWrite();
        app.MapDelete("/api/citation-links/{linkId:guid}", DeleteCitationLinkAsync).RequireTreeWrite();
        return app;
    }

    private static async Task<IResult> UpdateFactAsync(ClaimsPrincipal user, ConclusionEditService edits, Guid factId, FactEdit edit, CancellationToken ct)
    {
        await edits.UpdateFactAsync(ActorClaims.ToWebActor(user), factId, edit, ct);
        return Results.NoContent();
    }

    private static async Task<IResult> DeleteFactAsync(ClaimsPrincipal user, ConclusionEditService edits, Guid factId, CancellationToken ct)
    {
        await edits.DeleteFactAsync(ActorClaims.ToWebActor(user), factId, ct);
        return Results.NoContent();
    }

    private static async Task<IResult> UpdateRelationshipAsync(ClaimsPrincipal user, ConclusionEditService edits, Guid relationshipId, RelationshipEdit edit, CancellationToken ct)
    {
        await edits.UpdateRelationshipAsync(ActorClaims.ToWebActor(user), relationshipId, edit, ct);
        return Results.NoContent();
    }

    private static async Task<IResult> DeleteRelationshipAsync(ClaimsPrincipal user, ConclusionEditService edits, Guid relationshipId, CancellationToken ct)
    {
        await edits.DeleteRelationshipAsync(ActorClaims.ToWebActor(user), relationshipId, ct);
        return Results.NoContent();
    }

    private static async Task<IResult> DeleteCitationLinkAsync(ClaimsPrincipal user, ConclusionEditService edits, Guid linkId, CancellationToken ct)
    {
        await edits.DeleteCitationLinkAsync(ActorClaims.ToWebActor(user), linkId, ct);
        return Results.NoContent();
    }
}
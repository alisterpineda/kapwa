using System.Security.Claims;

using Kapwa.Api.Auth;
using Kapwa.Core.Services;

namespace Kapwa.Api.Rest;

public static class ConclusionEndpoints
{
    public static IEndpointRouteBuilder MapConclusions(this IEndpointRouteBuilder app)
    {
        app.MapPut("/api/facts/{factId:guid}", UpdateFactAsync).RequireWebWrite();
        app.MapDelete("/api/facts/{factId:guid}", DeleteFactAsync).RequireWebWrite();
        app.MapPut("/api/relationships/{relationshipId:guid}", UpdateRelationshipAsync).RequireWebWrite();
        app.MapDelete("/api/relationships/{relationshipId:guid}", DeleteRelationshipAsync).RequireWebWrite();
        app.MapPut("/api/citation-links/{linkId:guid}", UpdateCitationLinkAsync).RequireWebWrite();
        app.MapDelete("/api/citation-links/{linkId:guid}", DeleteCitationLinkAsync).RequireWebWrite();
        return app;
    }

    public sealed record RelationshipDetails(string RelationshipType, string? Status, string? Notes = null);

    public sealed record CitationLinkDetails(string? Quote, string? Note);

    private static Task<IResult> UpdateFactAsync(ClaimsPrincipal user, ConclusionEditService edits, Guid factId, FactEdit edit, CancellationToken ct) =>
        RestResults.WriteAsync(async () =>
        {
            await edits.UpdateFactAsync(ActorClaims.ToWebActor(user), factId, edit, ct);
            return Results.NoContent();
        });

    private static Task<IResult> DeleteFactAsync(ClaimsPrincipal user, ConclusionEditService edits, Guid factId, CancellationToken ct) =>
        RestResults.WriteAsync(async () =>
        {
            await edits.DeleteFactAsync(ActorClaims.ToWebActor(user), factId, ct);
            return Results.NoContent();
        });

    private static Task<IResult> UpdateRelationshipAsync(ClaimsPrincipal user, ConclusionEditService edits, Guid relationshipId, RelationshipDetails details, CancellationToken ct) =>
        RestResults.WriteAsync(async () =>
        {
            await edits.UpdateRelationshipAsync(ActorClaims.ToWebActor(user), relationshipId, details.RelationshipType, details.Status, details.Notes, ct);
            return Results.NoContent();
        });

    private static Task<IResult> DeleteRelationshipAsync(ClaimsPrincipal user, ConclusionEditService edits, Guid relationshipId, CancellationToken ct) =>
        RestResults.WriteAsync(async () =>
        {
            await edits.DeleteRelationshipAsync(ActorClaims.ToWebActor(user), relationshipId, ct);
            return Results.NoContent();
        });

    private static Task<IResult> UpdateCitationLinkAsync(ClaimsPrincipal user, ConclusionEditService edits, Guid linkId, CitationLinkDetails details, CancellationToken ct) =>
        RestResults.WriteAsync(async () =>
        {
            await edits.UpdateCitationLinkAsync(ActorClaims.ToWebActor(user), linkId, details.Quote, details.Note, ct);
            return Results.NoContent();
        });

    private static Task<IResult> DeleteCitationLinkAsync(ClaimsPrincipal user, ConclusionEditService edits, Guid linkId, CancellationToken ct) =>
        RestResults.WriteAsync(async () =>
        {
            await edits.DeleteCitationLinkAsync(ActorClaims.ToWebActor(user), linkId, ct);
            return Results.NoContent();
        });
}

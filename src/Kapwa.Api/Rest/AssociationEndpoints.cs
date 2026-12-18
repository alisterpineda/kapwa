using System.Security.Claims;

using Kapwa.Api.Auth;
using Kapwa.Core.Reads;
using Kapwa.Core.Services;

namespace Kapwa.Api.Rest;

public static class AssociationEndpoints
{
    public static IEndpointRouteBuilder MapAssociations(this IEndpointRouteBuilder app)
    {
        app.MapPost("/api/persons/{personId:guid}/associations", CreateAsync).RequireTreeWrite();
        app.MapPut("/api/associations/{associationId:guid}", UpdateAsync).RequireTreeWrite();
        app.MapDelete("/api/associations/{associationId:guid}", DeleteAsync).RequireTreeWrite();
        return app;
    }

    // The person in the route is the one who held the role; the other person, the role, the notes and the citations to cite come in the body.
    public sealed record NewPersonAssociation(Guid ToPersonId, string Role, int? Order = null, string? Notes = null, IReadOnlyList<ExistingCitation>? Citations = null);

    private static async Task<IResult> CreateAsync(ClaimsPrincipal user, AssociationService associations, Guid personId, NewPersonAssociation association, CancellationToken ct)
    {
        CreateAssociationResult created = await associations.CreateAsync(
            ActorClaims.ToWebActor(user),
            new NewAssociation(personId, association.ToPersonId, association.Role, association.Order, association.Notes, association.Citations),
            ct);
        return Results.Ok(new { id = created.AssociationId });
    }

    private static async Task<IResult> UpdateAsync(ClaimsPrincipal user, AssociationService associations, Guid associationId, AssociationEdit edit, CancellationToken ct)
    {
        await associations.UpdateAsync(ActorClaims.ToWebActor(user), associationId, edit, ct);
        return Results.NoContent();
    }

    private static async Task<IResult> DeleteAsync(ClaimsPrincipal user, AssociationService associations, Guid associationId, CancellationToken ct)
    {
        await associations.DeleteAsync(ActorClaims.ToWebActor(user), associationId, ct);
        return Results.NoContent();
    }
}

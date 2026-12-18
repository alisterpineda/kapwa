using System.Security.Claims;

using Kapwa.Api.Auth;
using Kapwa.Core.Services;

namespace Kapwa.Api.Rest;

public static class RelationshipEndpoints
{
    public static IEndpointRouteBuilder MapRelationships(this IEndpointRouteBuilder app)
    {
        app.MapPut("/api/relationships/{relationshipId:guid}", UpdateAsync).RequireTreeWrite();
        app.MapDelete("/api/relationships/{relationshipId:guid}", DeleteAsync).RequireTreeWrite();
        return app;
    }

    private static async Task<IResult> UpdateAsync(ClaimsPrincipal user, RelationshipService relationships, Guid relationshipId, RelationshipEdit edit, CancellationToken ct)
    {
        await relationships.UpdateAsync(ActorClaims.ToWebActor(user), relationshipId, edit, ct);
        return Results.NoContent();
    }

    private static async Task<IResult> DeleteAsync(ClaimsPrincipal user, RelationshipService relationships, Guid relationshipId, CancellationToken ct)
    {
        await relationships.DeleteAsync(ActorClaims.ToWebActor(user), relationshipId, ct);
        return Results.NoContent();
    }
}

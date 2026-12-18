using System.Security.Claims;

using Kapwa.Api.Auth;
using Kapwa.Core.Services;

namespace Kapwa.Api.Rest;

public static class FactEndpoints
{
    public static IEndpointRouteBuilder MapFacts(this IEndpointRouteBuilder app)
    {
        app.MapPut("/api/facts/{factId:guid}", UpdateAsync).RequireTreeWrite();
        app.MapDelete("/api/facts/{factId:guid}", DeleteAsync).RequireTreeWrite();
        return app;
    }

    private static async Task<IResult> UpdateAsync(ClaimsPrincipal user, FactService facts, Guid factId, FactEdit edit, CancellationToken ct)
    {
        await facts.UpdateAsync(ActorClaims.ToWebActor(user), factId, edit, ct);
        return Results.NoContent();
    }

    private static async Task<IResult> DeleteAsync(ClaimsPrincipal user, FactService facts, Guid factId, CancellationToken ct)
    {
        await facts.DeleteAsync(ActorClaims.ToWebActor(user), factId, ct);
        return Results.NoContent();
    }
}

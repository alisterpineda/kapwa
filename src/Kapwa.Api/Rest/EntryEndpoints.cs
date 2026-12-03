using System.Security.Claims;

using Kapwa.Api.Auth;
using Kapwa.Core.Batches;
using Kapwa.Core.Evidence;
using Kapwa.Core.Services;

namespace Kapwa.Api.Rest;

public static class EntryEndpoints
{
    public static IEndpointRouteBuilder MapEntries(this IEndpointRouteBuilder app)
    {
        app.MapPost("/api/entries", CreateAsync).RequireWebWrite();
        app.MapPut("/api/entries/{citationId:guid}", UpdateAsync).RequireWebWrite();
        app.MapDelete("/api/entries/{citationId:guid}", DeleteAsync).RequireWebWrite();
        return app;
    }

    private static Task<IResult> CreateAsync(ClaimsPrincipal user, EntrySaveService entries, EntrySave entry, CancellationToken ct) =>
        RestResults.WriteAsync(async () => Results.Ok(await entries.CreateAsync(ActorClaims.ToWebActor(user), entry, ct)));

    private static Task<IResult> DeleteAsync(ClaimsPrincipal user, EntrySaveService entries, Guid citationId, string? conclusions, CancellationToken ct) =>
        RestResults.WriteAsync(async () =>
        {
            if (conclusions is not (null or "keep" or "remove"))
            {
                throw new BatchRejectedException("invalid_value", "conclusions is keep or remove.");
            }

            await entries.DeleteAsync(ActorClaims.ToWebActor(user), citationId, conclusions == "remove", ct);
            return Results.NoContent();
        });

    private static Task<IResult> UpdateAsync(ClaimsPrincipal user, EntrySaveService entries, Guid citationId, EntrySave entry, CancellationToken ct) =>
        RestResults.WriteAsync(async () =>
        {
            await entries.UpdateAsync(ActorClaims.ToWebActor(user), citationId, entry, ct);
            return Results.NoContent();
        });
}

using System.Security.Claims;

using Kapwa.Api.Auth;
using Kapwa.Core.Reads;
using Kapwa.Core.Services;

namespace Kapwa.Api.Rest;

public static class RepositoryEndpoints
{
    public static IEndpointRouteBuilder MapRepositories(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/repositories/{repositoryId:guid}", GetAsync).RequireWebSession();
        app.MapPost("/api/repositories", CreateAsync).RequireWebWrite();
        app.MapPut("/api/repositories/{repositoryId:guid}", UpdateAsync).RequireWebWrite();
        app.MapDelete("/api/repositories/{repositoryId:guid}", DeleteAsync).RequireWebWrite();
        return app;
    }

    public sealed record RepositoryDetails(string Name, string? Notes = null, string? Url = null);

    private static async Task<IResult> GetAsync(ClaimsPrincipal user, RepositoryService repositories, Guid repositoryId, CancellationToken ct)
    {
        RepositoryPageView? view = await repositories.GetAsync(ActorClaims.ToWebActor(user), repositoryId, ct);
        return view is null ? RestResults.NotFound("repository_not_found", "No such repository.") : Results.Ok(view);
    }

    private static Task<IResult> CreateAsync(ClaimsPrincipal user, RepositoryService repositories, RepositoryDetails details, CancellationToken ct) =>
        RestResults.WriteAsync(async () =>
        {
            Guid id = await repositories.CreateAsync(ActorClaims.ToWebActor(user), details.Name, details.Notes, details.Url, ct);
            return Results.Ok(new { id });
        });

    private static Task<IResult> UpdateAsync(ClaimsPrincipal user, RepositoryService repositories, Guid repositoryId, RepositoryDetails details, CancellationToken ct) =>
        RestResults.WriteAsync(async () =>
        {
            await repositories.UpdateAsync(ActorClaims.ToWebActor(user), repositoryId, details.Name, details.Notes, details.Url, ct);
            return Results.NoContent();
        });

    private static Task<IResult> DeleteAsync(ClaimsPrincipal user, RepositoryService repositories, Guid repositoryId, CancellationToken ct) =>
        RestResults.WriteAsync(async () =>
        {
            await repositories.DeleteAsync(ActorClaims.ToWebActor(user), repositoryId, ct);
            return Results.NoContent();
        });
}

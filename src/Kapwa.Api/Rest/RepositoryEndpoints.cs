using System.Security.Claims;

using Kapwa.Api.Auth;
using Kapwa.Core.Reads;
using Kapwa.Core.Services;

namespace Kapwa.Api.Rest;

public static class RepositoryEndpoints
{
    public static IEndpointRouteBuilder MapRepositories(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/repositories/{repositoryId:guid}", GetAsync).RequireTreeRead();
        app.MapPost("/api/repositories", CreateAsync).RequireTreeWrite();
        app.MapPut("/api/repositories/{repositoryId:guid}", UpdateAsync).RequireTreeWrite();
        app.MapDelete("/api/repositories/{repositoryId:guid}", DeleteAsync).RequireTreeWrite();
        return app;
    }

    public sealed record RepositoryDetails(string Name, string? Notes = null, string? Url = null);

    private static async Task<IResult> GetAsync(ClaimsPrincipal user, RepositoryService repositories, Guid repositoryId, CancellationToken ct)
    {
        RepositoryPageView? view = await repositories.GetAsync(ActorClaims.ToReadActor(user), repositoryId, ct);
        return view is null ? RestResults.NotFound("repository_not_found", "No such repository.") : Results.Ok(view);
    }

    private static async Task<IResult> CreateAsync(ClaimsPrincipal user, RepositoryService repositories, RepositoryDetails details, CancellationToken ct)
    {
        Guid id = await repositories.CreateAsync(ActorClaims.ToWebActor(user), details.Name, details.Notes, details.Url, ct);
        return Results.Ok(new { id });
    }

    private static async Task<IResult> UpdateAsync(ClaimsPrincipal user, RepositoryService repositories, Guid repositoryId, RepositoryDetails details, CancellationToken ct)
    {
        await repositories.UpdateAsync(ActorClaims.ToWebActor(user), repositoryId, details.Name, details.Notes, details.Url, ct);
        return Results.NoContent();
    }

    private static async Task<IResult> DeleteAsync(ClaimsPrincipal user, RepositoryService repositories, Guid repositoryId, CancellationToken ct)
    {
        await repositories.DeleteAsync(ActorClaims.ToWebActor(user), repositoryId, ct);
        return Results.NoContent();
    }
}
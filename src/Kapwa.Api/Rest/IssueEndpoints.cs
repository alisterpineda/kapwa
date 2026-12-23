using System.Security.Claims;

using Kapwa.Api.Auth;
using Kapwa.Core.Reads;
using Kapwa.Core.Services;

namespace Kapwa.Api.Rest;

public static class IssueEndpoints
{
    public static IEndpointRouteBuilder MapIssues(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/issues", ListAsync).RequireTreeWriterRead();
        app.MapGet("/api/issues/counts", CountAsync).RequireTreeWriterRead();
        app.MapPost("/api/issues/dismiss", DismissAsync).RequireTreeWrite();
        app.MapPost("/api/issues/restore", RestoreAsync).RequireTreeWrite();
        app.MapPost("/api/issues/make-private", MakePrivateAsync).RequireTreeWrite();
        return app;
    }

    public sealed record IssueKeys(IReadOnlyList<string?>? Keys = null);

    public sealed record IssuesRead(IReadOnlyList<ReadIssue?>? Issues = null);

    // How many of the issues sent were acted on; the rest were no longer issues.
    public sealed record IssuesChanged(int Count);

    private static async Task<IResult> DismissAsync(ClaimsPrincipal user, IssueService issues, IssuesRead body, CancellationToken ct)
    {
        int count = await issues.DismissAsync(ActorClaims.ToWebActor(user), body.Issues, ct);
        return Results.Ok(new IssuesChanged(count));
    }

    private static async Task<IResult> RestoreAsync(ClaimsPrincipal user, IssueService issues, IssueKeys body, CancellationToken ct)
    {
        int count = await issues.RestoreAsync(ActorClaims.ToWebActor(user), body.Keys, ct);
        return Results.Ok(new IssuesChanged(count));
    }

    private static async Task<IResult> MakePrivateAsync(ClaimsPrincipal user, IssueService issues, IssueKeys body, CancellationToken ct)
    {
        int count = await issues.MakePrivateAsync(ActorClaims.ToWebActor(user), body.Keys, ct);
        return Results.Ok(new IssuesChanged(count));
    }

    private static async Task<IResult> CountAsync(ClaimsPrincipal user, IssueService issues, CancellationToken ct) =>
        Results.Ok(await issues.CountAsync(ActorClaims.ToReadActor(user), ct));

    private static async Task<IResult> ListAsync(ClaimsPrincipal user, IssueService issues, HttpRequest request, CancellationToken ct) =>
        Results.Ok(await issues.ListAsync(ActorClaims.ToReadActor(user), IssueListQuery.Parse(ListParameters.Of(request)), ct));
}

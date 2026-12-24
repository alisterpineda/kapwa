using System.Security.Claims;

using Kapwa.Api.Auth;
using Kapwa.Core.Reads;
using Kapwa.Core.Services;
using Kapwa.Core.Writes;

namespace Kapwa.Api.Rest;

public static class MemoEndpoints
{
    public static IEndpointRouteBuilder MapMemos(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/memos/{memoId:guid}", GetAsync).RequireTreeRead();
        app.MapPost("/api/memos", CreateAsync).RequireTreeWrite();
        app.MapPut("/api/memos/{memoId:guid}", UpdateAsync).RequireTreeWrite();
        app.MapDelete("/api/memos/{memoId:guid}", DeleteAsync).RequireTreeWrite();
        app.MapPost("/api/memos/{memoId:guid}/links", AddLinksAsync).RequireTreeWrite();
        app.MapDelete("/api/memos/{memoId:guid}/links/{linkId:guid}", RemoveLinkAsync).RequireTreeWrite();
        return app;
    }

    public sealed record MemoLinks(IReadOnlyList<MemoTarget>? Links = null);

    private static async Task<IResult> GetAsync(ClaimsPrincipal user, MemoService memos, Guid memoId, CancellationToken ct)
    {
        MemoView? view = await memos.GetAsync(ActorClaims.ToReadActor(user), memoId, ct);
        return view is null ? RestResults.NotFound("memo_not_found", "No such memo.") : Results.Ok(view);
    }

    private static async Task<IResult> CreateAsync(ClaimsPrincipal user, MemoService memos, NewMemo memo, CancellationToken ct)
    {
        CreateMemoResult created = await memos.CreateAsync(ActorClaims.ToWebActor(user), memo, ct);
        return Results.Ok(new { id = created.MemoId });
    }

    private static async Task<IResult> UpdateAsync(ClaimsPrincipal user, MemoService memos, Guid memoId, MemoEdit edit, CancellationToken ct)
    {
        await memos.UpdateAsync(ActorClaims.ToWebActor(user), memoId, edit, ct);
        return Results.NoContent();
    }

    private static async Task<IResult> DeleteAsync(ClaimsPrincipal user, MemoService memos, Guid memoId, CancellationToken ct)
    {
        await memos.DeleteAsync(ActorClaims.ToWebActor(user), memoId, ct);
        return Results.NoContent();
    }

    private static async Task<IResult> AddLinksAsync(ClaimsPrincipal user, MemoService memos, Guid memoId, MemoLinks links, CancellationToken ct)
    {
        IReadOnlyList<Guid> ids = await memos.AddLinksAsync(ActorClaims.ToWebActor(user), memoId, links.Links, ct);
        return Results.Ok(new { ids });
    }

    private static async Task<IResult> RemoveLinkAsync(ClaimsPrincipal user, MemoService memos, Guid memoId, Guid linkId, CancellationToken ct)
    {
        await memos.RemoveLinkAsync(ActorClaims.ToWebActor(user), memoId, linkId, ct);
        return Results.NoContent();
    }
}

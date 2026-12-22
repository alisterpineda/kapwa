using System.Security.Claims;

using Kapwa.Api.Auth;
using Kapwa.Core.Reads;
using Kapwa.Core.Services;
using Kapwa.Core.Writes;

namespace Kapwa.Api.Rest;

public static class ResearchNoteEndpoints
{
    public static IEndpointRouteBuilder MapResearchNotes(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/research-notes/{noteId:guid}", GetAsync).RequireTreeRead();
        app.MapPost("/api/research-notes", CreateAsync).RequireTreeWrite();
        app.MapPut("/api/research-notes/{noteId:guid}", UpdateAsync).RequireTreeWrite();
        app.MapDelete("/api/research-notes/{noteId:guid}", DeleteAsync).RequireTreeWrite();
        app.MapPost("/api/research-notes/{noteId:guid}/links", AddLinksAsync).RequireTreeWrite();
        app.MapDelete("/api/research-notes/{noteId:guid}/links/{linkId:guid}", RemoveLinkAsync).RequireTreeWrite();
        return app;
    }

    public sealed record ResearchNoteLinks(IReadOnlyList<ResearchNoteTarget>? Links = null);

    private static async Task<IResult> GetAsync(ClaimsPrincipal user, ResearchNoteService notes, Guid noteId, CancellationToken ct)
    {
        ResearchNoteView? view = await notes.GetAsync(ActorClaims.ToReadActor(user), noteId, ct);
        return view is null ? RestResults.NotFound("research_note_not_found", "No such research note.") : Results.Ok(view);
    }

    private static async Task<IResult> CreateAsync(ClaimsPrincipal user, ResearchNoteService notes, NewResearchNote note, CancellationToken ct)
    {
        CreateResearchNoteResult created = await notes.CreateAsync(ActorClaims.ToWebActor(user), note, ct);
        return Results.Ok(new { id = created.NoteId });
    }

    private static async Task<IResult> UpdateAsync(ClaimsPrincipal user, ResearchNoteService notes, Guid noteId, ResearchNoteEdit edit, CancellationToken ct)
    {
        await notes.UpdateAsync(ActorClaims.ToWebActor(user), noteId, edit, ct);
        return Results.NoContent();
    }

    private static async Task<IResult> DeleteAsync(ClaimsPrincipal user, ResearchNoteService notes, Guid noteId, CancellationToken ct)
    {
        await notes.DeleteAsync(ActorClaims.ToWebActor(user), noteId, ct);
        return Results.NoContent();
    }

    private static async Task<IResult> AddLinksAsync(ClaimsPrincipal user, ResearchNoteService notes, Guid noteId, ResearchNoteLinks links, CancellationToken ct)
    {
        IReadOnlyList<Guid> ids = await notes.AddLinksAsync(ActorClaims.ToWebActor(user), noteId, links.Links, ct);
        return Results.Ok(new { ids });
    }

    private static async Task<IResult> RemoveLinkAsync(ClaimsPrincipal user, ResearchNoteService notes, Guid noteId, Guid linkId, CancellationToken ct)
    {
        await notes.RemoveLinkAsync(ActorClaims.ToWebActor(user), noteId, linkId, ct);
        return Results.NoContent();
    }
}

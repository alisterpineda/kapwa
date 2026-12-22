using System.Linq.Expressions;

using Kapwa.Core.Model;
using Kapwa.Core.Reads;

using Microsoft.EntityFrameworkCore;

namespace Kapwa.Core.Writes;

// The record a research note links to: exactly one of the IDs is given.
public sealed record ResearchNoteTarget(
    Guid? PersonId = null,
    Guid? FactId = null,
    Guid? RelationshipId = null,
    Guid? CitationId = null,
    Guid? SourceId = null,
    Guid? RepositoryId = null,
    Guid? NoteId = null);

public partial class TreeWrites
{
    public async Task<Guid> CreateResearchNoteAsync(string title, string? text, string? date, string? state, CancellationToken ct)
    {
        RequireRun();

        ResearchNote note = new() { CreatedAt = clock.GetUtcNow(), Title = title };
        SetResearchNote(note, title, text, date, state);
        db.ResearchNotes.Add(note);
        await db.SaveChangesAsync(ct);
        return note.Id;
    }

    public async Task UpdateResearchNoteAsync(Guid noteId, string title, string? text, string? date, string? state, CancellationToken ct)
    {
        RequireRun();

        ResearchNote note = await LoadAsync<ResearchNote>(noteId, ct);
        SetResearchNote(note, title, text, date, state);
        MarkUpdated(note);
        await db.SaveChangesAsync(ct);
    }

    // Links a note to the one record the target names. A citation takes the note's next citation number.
    public async Task<Guid> CreateResearchNoteLinkAsync(Guid noteId, ResearchNoteTarget target, CancellationToken ct)
    {
        RequireRun();
        (string RecordType, Guid? Id)[] targets =
        [
            (RecordTypes.Person, target.PersonId),
            (RecordTypes.Fact, target.FactId),
            (RecordTypes.Relationship, target.RelationshipId),
            (RecordTypes.Citation, target.CitationId),
            (RecordTypes.Source, target.SourceId),
            (RecordTypes.Repository, target.RepositoryId),
            (RecordTypes.ResearchNote, target.NoteId),
        ];
        if (targets.Where(t => t.Id is not null).ToArray() is not [(string recordType, Guid targetId)])
        {
            throw new WriteRejectedException(
                "invalid_value", "A research note link names exactly one of a person, fact, relationship, citation, source, repository and research note.");
        }

        await ResolveAsync<ResearchNote>(noteId, ct);
        if (target.NoteId == noteId)
        {
            throw new WriteRejectedException("invalid_value", "A research note cannot link to itself.");
        }

        ResearchNoteLink link = new()
        {
            CreatedAt = clock.GetUtcNow(),
            NoteId = noteId,
            PersonId = target.PersonId is { } person ? await ResolveAsync<Person>(person, ct) : null,
            FactId = target.FactId is { } fact ? await ResolveAsync<Fact>(fact, ct) : null,
            RelationshipId = target.RelationshipId is { } relationship ? await ResolveAsync<Relationship>(relationship, ct) : null,
            CitationId = target.CitationId is { } citation ? await ResolveAsync<Citation>(citation, ct) : null,
            SourceId = target.SourceId is { } source ? await ResolveAsync<Source>(source, ct) : null,
            RepositoryId = target.RepositoryId is { } repository ? await ResolveAsync<Repository>(repository, ct) : null,
            LinkedNoteId = target.NoteId is { } other ? await ResolveAsync<ResearchNote>(other, ct) : null,
        };

        // A link between two notes shows on both, so one that runs the other way already links them.
        if (await db.ResearchNoteLinks.Where(l => l.NoteId == noteId).AnyAsync(ResearchNoteLinksTo[recordType](targetId), ct)
            || await db.ResearchNoteLinks.AnyAsync(l => l.NoteId == target.NoteId && l.LinkedNoteId == noteId, ct))
        {
            throw new WriteRejectedException("already_linked", "The research note already links to that record.");
        }

        if (link.CitationId is not null)
        {
            link.Number = await ReadQueries.NextCitationNumberAsync(db, noteId, ct);
        }

        db.ResearchNoteLinks.Add(link);
        await db.SaveChangesAsync(ct);
        return link.Id;
    }

    private static void SetResearchNote(ResearchNote note, string title, string? text, string? date, string? state)
    {
        CheckRequiredText(title, TextLimits.Short, "A research note needs a title.");
        CheckText(text, TextLimits.Notes);
        CheckOptionalMember(state, Vocabulary.ResearchNoteStates, "invalid_value", "The research note state");
        SetDate(note, date);
        note.Title = title;
        note.Text = text;
        note.State = state;
        note.SearchText = TextNormalizer.ResearchNoteSearchText(title, text);
    }

    // The note links that point at a record, for each record type a note links to.
    private static readonly Dictionary<string, Func<Guid, Expression<Func<ResearchNoteLink, bool>>>> ResearchNoteLinksTo = new()
    {
        [RecordTypes.Person] = id => l => l.PersonId == id,
        [RecordTypes.Fact] = id => l => l.FactId == id,
        [RecordTypes.Relationship] = id => l => l.RelationshipId == id,
        [RecordTypes.Citation] = id => l => l.CitationId == id,
        [RecordTypes.Source] = id => l => l.SourceId == id,
        [RecordTypes.Repository] = id => l => l.RepositoryId == id,
        [RecordTypes.ResearchNote] = id => l => l.LinkedNoteId == id,
    };

    // A note goes with its own links; those other notes hold to it go as any deleted record's do.
    private async Task DeleteResearchNoteAsync(Guid id, CancellationToken ct)
    {
        await DeleteRowsAsync<ResearchNoteLink>(l => l.NoteId == id, ct);
        await DeleteRowAsync<ResearchNote>(id, null, ct);
    }
}

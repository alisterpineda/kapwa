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
    public async Task<Guid> CreateResearchNoteAsync(ResearchNoteValues values, CancellationToken ct)
    {
        RequireRun();

        ResearchNote note = new() { CreatedAt = clock.GetUtcNow(), Title = values.Title };
        SetResearchNote(note, values);
        db.ResearchNotes.Add(note);
        await db.SaveChangesAsync(ct);
        return note.Id;
    }

    public async Task UpdateResearchNoteAsync(Guid noteId, ResearchNoteValues values, CancellationToken ct)
    {
        RequireRun();

        ResearchNote note = await LoadAsync<ResearchNote>(noteId, ct);
        SetResearchNote(note, values);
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
            throw ResearchNoteAlreadyLinked();
        }

        if (link.CitationId is not null)
        {
            link.Number = await ReadQueries.NextCitationNumberAsync(db, noteId, ct);
        }

        db.ResearchNoteLinks.Add(link);
        await db.SaveChangesAsync(ct);
        return link.Id;
    }

    // Points a note's link to a person, fact or relationship at another of those. A link to anything else stays where it is.
    public async Task MoveResearchNoteLinkAsync(Guid researchNoteLinkId, ResearchNoteTarget target, CancellationToken ct)
    {
        RequireRun();
        (string RecordType, Guid? Id)[] targets =
        [
            (RecordTypes.Person, target.PersonId),
            (RecordTypes.Fact, target.FactId),
            (RecordTypes.Relationship, target.RelationshipId),
        ];
        ResearchNoteTarget movable = new(target.PersonId, target.FactId, target.RelationshipId);
        if (target != movable || targets.Where(t => t.Id is not null).ToArray() is not [(string recordType, Guid targetId)])
        {
            throw UnmovableResearchNoteLink();
        }

        ResearchNoteLink link = await LoadAsync<ResearchNoteLink>(researchNoteLinkId, ct);
        if (link is { PersonId: null, FactId: null, RelationshipId: null })
        {
            throw UnmovableResearchNoteLink();
        }

        Guid? personId = target.PersonId is { } person ? await ResolveAsync<Person>(person, ct) : null;
        Guid? factId = target.FactId is { } fact ? await ResolveAsync<Fact>(fact, ct) : null;
        Guid? relationshipId = target.RelationshipId is { } relationship ? await ResolveAsync<Relationship>(relationship, ct) : null;
        if (await db.ResearchNoteLinks.Where(l => l.NoteId == link.NoteId && l.Id != link.Id).AnyAsync(ResearchNoteLinksTo[recordType](targetId), ct))
        {
            throw ResearchNoteAlreadyLinked();
        }

        link.PersonId = personId;
        link.FactId = factId;
        link.RelationshipId = relationshipId;
        MarkUpdated(link);
        await db.SaveChangesAsync(ct);
    }

    private static WriteRejectedException ResearchNoteAlreadyLinked() =>
        new("already_linked", "The research note already links to that record.");

    private static WriteRejectedException UnmovableResearchNoteLink() =>
        new("invalid_value", "A research note link moves only between a person, a fact and a relationship, to exactly one of them.");

    private static void SetResearchNote(ResearchNote note, ResearchNoteValues values)
    {
        CheckRequiredText(values.Title, TextLimits.Short, "A research note needs a title.");
        CheckText(values.Text, TextLimits.Notes);
        CheckOptionalMember(values.State, Vocabulary.ResearchNoteStates, "invalid_value", "The research note state");
        SetDate(note, values.Date);
        note.Title = values.Title;
        note.Text = values.Text;
        note.State = values.State;
        note.IsPrivate = values.IsPrivate;
        note.SearchText = TextNormalizer.ResearchNoteSearchText(values.Title, values.Text);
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

using Kapwa.Core.Model;
using Kapwa.Core.Reads;
using Kapwa.Core.Writes;

using Microsoft.EntityFrameworkCore;

namespace Kapwa.Core.Services;

public class ResearchNoteService(TreeWriter writer, TreeWrites writes, KapwaDbContext db, IReadProjection projection, ReadAudience audience)
{
    // The most links one write may add.
    private const int MaxLinks = 50;

    public async Task<ResearchNoteView?> GetAsync(Actor actor, Guid noteId, CancellationToken ct)
    {
        AudienceRules rules = await audience.ForAsync(actor, ct);
        ResearchNote? note = await db.ResearchNotes.AsNoTracking().FirstOrDefaultAsync(n => n.Id == noteId, ct);
        if (note is null)
        {
            return null;
        }

        return projection.Project(rules, await ViewAsync(rules, note, ct));
    }

    public async Task<CreateResearchNoteResult> CreateAsync(Actor actor, NewResearchNote note, CancellationToken ct)
    {
        IReadOnlyList<ResearchNoteTarget> targets = note.Links ?? [];
        CheckTargets(targets);

        (Guid? batchId, Guid noteId) = await writer.RunAsync(
            actor,
            async ct =>
            {
                Guid id = await writes.CreateResearchNoteAsync(new(note.Title, note.Text, note.Date, note.State, note.IsPrivate), ct);
                await LinkAsync(id, targets, ct);
                return id;
            },
            ct);
        return new CreateResearchNoteResult(batchId ?? throw new InvalidOperationException("The write saved nothing."), noteId);
    }

    // Links the note to each record in one batch, and answers the links' IDs in the order the records were given.
    public async Task<IReadOnlyList<Guid>> AddLinksAsync(Actor actor, Guid noteId, IReadOnlyList<ResearchNoteTarget>? targets, CancellationToken ct)
    {
        if (targets is not { Count: > 0 })
        {
            throw new WriteRejectedException("invalid_value", "Give at least one link.");
        }

        CheckTargets(targets);
        (_, List<Guid> linkIds) = await writer.RunAsync(actor, ct => LinkAsync(noteId, targets, ct), ct);
        return linkIds;
    }

    // Removes a link of this note: one it holds, or one another note holds to it.
    public async Task RemoveLinkAsync(Actor actor, Guid noteId, Guid linkId, CancellationToken ct) =>
        await writer.RunAsync(actor, ct => RemoveOwnLinkAsync(noteId, linkId, ct), ct);

    // Replaces the note's title, text, date and state: one the edit leaves out is emptied. Whether the note is private stays as
    // it is stored unless the edit says.
    public async Task UpdateAsync(Actor actor, Guid noteId, ResearchNoteEdit edit, CancellationToken ct) =>
        await writer.RunAsync(
            actor,
            async ct =>
            {
                ResearchNote stored = await db.ResearchNotes.AsNoTracking().SingleOrDefaultAsync(n => n.Id == noteId, ct)
                    ?? throw new WriteRejectedException("record_not_found", "The research note does not exist.");
                await writes.UpdateResearchNoteAsync(noteId, new(edit.Title, edit.Text, edit.Date, edit.State, edit.IsPrivate ?? stored.IsPrivate), ct);
            },
            ct);

    // Changes the values the patch gives, empties those Clear lists and keeps the rest, then removes the links it names and adds
    // the new ones, all in one batch.
    public async Task<UpdateResult> PatchAsync(Actor actor, Guid noteId, ResearchNotePatch patch, CancellationToken ct)
    {
        HashSet<string> clear = PatchValues.Cleared(patch.Clear, ["text", "date", "state"]);
        IReadOnlyList<ResearchNoteTarget> targets = patch.AddLinks ?? [];
        CheckTargets(targets);

        Guid? batchId = await writer.RunAsync(
            actor,
            async ct =>
            {
                ResearchNote stored = await db.ResearchNotes.AsNoTracking().SingleOrDefaultAsync(n => n.Id == noteId, ct)
                    ?? throw new WriteRejectedException("record_not_found", "The research note does not exist.");
                await writes.UpdateResearchNoteAsync(
                    noteId,
                    new(
                        patch.Title ?? stored.Title,
                        PatchValues.Overlay("text", patch.Text, stored.Text, clear),
                        PatchValues.Overlay("date", patch.Date, stored.Date, clear),
                        PatchValues.Overlay("state", patch.State, stored.State, clear),
                        patch.IsPrivate ?? stored.IsPrivate),
                    ct);
                foreach (Guid linkId in patch.RemoveLinkIds ?? [])
                {
                    await RemoveOwnLinkAsync(noteId, linkId, ct);
                }

                await LinkAsync(noteId, targets, ct);
            },
            ct);
        return new UpdateResult(batchId, noteId);
    }

    // Deletes a note with its links.
    public async Task<DeleteResult> DeleteAsync(Actor actor, Guid noteId, CancellationToken ct) =>
        new(await writer.RunAsync(actor, ct => writes.DeleteAsync(RecordTypes.ResearchNote, noteId, ct), ct));

    private static void CheckTargets(IReadOnlyList<ResearchNoteTarget> targets)
    {
        if (targets.Count > MaxLinks)
        {
            throw new WriteRejectedException("invalid_value", $"Add at most {MaxLinks} links at once.");
        }

        if (targets.Any(t => t is null))
        {
            throw new WriteRejectedException("invalid_value", "Each link must name a record.");
        }
    }

    // Removes a link that has the note at either end, and refuses any other.
    private async Task RemoveOwnLinkAsync(Guid noteId, Guid linkId, CancellationToken ct)
    {
        if (!await db.ResearchNoteLinks.AnyAsync(l => l.Id == linkId && (l.NoteId == noteId || l.LinkedNoteId == noteId), ct))
        {
            throw new WriteRejectedException("record_not_found", "The research note has no such link.");
        }

        await writes.DeleteAsync(RecordTypes.ResearchNoteLink, linkId, ct);
    }

    private async Task<List<Guid>> LinkAsync(Guid noteId, IReadOnlyList<ResearchNoteTarget> targets, CancellationToken ct)
    {
        List<Guid> linkIds = [];
        foreach (ResearchNoteTarget target in targets)
        {
            linkIds.Add(await writes.CreateResearchNoteLinkAsync(noteId, target, ct));
        }

        return linkIds;
    }

    // Each list follows the order the links were made in, the citations the order of their numbers.
    private async Task<ResearchNoteView> ViewAsync(AudienceRules rules, ResearchNote note, CancellationToken ct)
    {
        IQueryable<ResearchNoteLink> links = db.ResearchNoteLinks.AsNoTracking().Where(l => l.NoteId == note.Id);

        var personRows = await (
            from l in links
            join p in db.Persons on l.PersonId equals p.Id
            orderby l.CreatedAt, l.Id
            select new { LinkId = l.Id, PersonId = p.Id })
            .ToListAsync(ct);
        var factRows = await (
            from l in links
            join f in db.Facts.AsNoTracking() on l.FactId equals f.Id
            orderby l.CreatedAt, l.Id
            select new { LinkId = l.Id, Fact = f })
            .ToListAsync(ct);
        var relationshipRows = await (
            from l in links
            join r in db.Relationships.AsNoTracking() on l.RelationshipId equals r.Id
            orderby l.CreatedAt, l.Id
            select new { LinkId = l.Id, Relationship = r })
            .ToListAsync(ct);

        Guid[] factIds = factRows.Select(r => r.Fact.Id).ToArray();
        List<FactParticipant> participants = await db.FactParticipants.AsNoTracking()
            .Where(p => factIds.Contains(p.FactId))
            .OrderBy(p => p.CreatedAt)
            .ThenBy(p => p.Id)
            .ToListAsync(ct);
        ILookup<Guid, FactParticipant> participantsOf = participants.ToLookup(p => p.FactId);
        var sharedFacts = factRows
            .Select(r => (r.LinkId, r.Fact, Share: rules.ShareOf(participantsOf[r.Fact.Id].Select(p => (p.PersonId, p.Role)))))
            .Where(r => r.Share != FactShare.Dropped)
            .ToList();

        Guid[] personIds =
        [
            .. personRows.Select(r => r.PersonId),
            .. participants.Select(p => p.PersonId),
            .. relationshipRows.SelectMany(r => new[] { r.Relationship.FromPersonId, r.Relationship.ToPersonId }),
        ];
        Dictionary<Guid, string?> firstNames = await ReadQueries.FirstNamesAsync(db, personIds, ct);
        Dictionary<Guid, string> sexes = await ReadQueries.SexesAsync(db, personIds, ct);
        Dictionary<Guid, (Fact? Birth, Fact? Death)> lives = await ReadQueries.PreferredLifeFactsAsync(db, personIds, ct);
        RelatedPersonView Related(Guid id) => ReadQueries.ViewRelated(id, firstNames, sexes, lives);

        var citationRows = await (
            from l in links
            join c in db.Citations.AsNoTracking() on l.CitationId equals c.Id
            join s in db.Sources.AsNoTracking() on c.SourceId equals s.Id
            orderby l.Number
            select new { LinkId = l.Id, l.Number, Citation = c, Source = s })
            .ToListAsync(ct);
        var sourceRows = await (
            from l in links
            join s in db.Sources on l.SourceId equals s.Id
            orderby l.CreatedAt, l.Id
            select new { LinkId = l.Id, s.Id, s.Title })
            .ToListAsync(ct);
        var repositoryRows = await (
            from l in links
            join r in db.Repositories on l.RepositoryId equals r.Id
            orderby l.CreatedAt, l.Id
            select new { LinkId = l.Id, r.Id, r.Name })
            .ToListAsync(ct);
        var noteRows = await (
            from l in db.ResearchNoteLinks.AsNoTracking()
            from n in db.ResearchNotes.AsNoTracking()
            where (l.NoteId == note.Id && n.Id == l.LinkedNoteId) || (l.LinkedNoteId == note.Id && n.Id == l.NoteId)
            orderby l.CreatedAt, l.Id
            select new { LinkId = l.Id, n.Id, n.State, n.Date, n.Title })
            .ToListAsync(ct);

        return new ResearchNoteView(
            note.Id,
            note.Version,
            note.State,
            note.Date,
            note.CreatedAt,
            await ReadQueries.NextCitationNumberAsync(db, note.Id, ct),
            People: [.. personRows.Select(r => new ResearchNotePersonView(r.LinkId, Related(r.PersonId)))],
            Facts:
            [
                .. sharedFacts.Select(r => new ResearchNoteFactView(
                    r.LinkId,
                    r.Fact.Id,
                    r.Fact.Type,
                    r.Share == FactShare.Stripped ? null : ReadQueries.ViewDate(r.Fact),
                    [.. participantsOf[r.Fact.Id].Select(p => p.PersonId).Distinct().Select(Related)],
                    new UntrustedResearchNoteFactText(r.Share == FactShare.Stripped ? null : r.Fact.Value))),
            ],
            Relationships:
            [
                .. relationshipRows.Select(r => new ResearchNoteRelationshipView(
                    r.LinkId,
                    r.Relationship.Id,
                    r.Relationship.RelationshipType,
                    r.Relationship.Status,
                    Related(r.Relationship.FromPersonId),
                    Related(r.Relationship.ToPersonId))),
            ],
            Citations:
            [
                .. citationRows.Select(r => new ResearchNoteCitationView(
                    r.LinkId,
                    r.Number!.Value,
                    r.Citation.Id,
                    r.Source.Id,
                    ReadQueries.RecordDate(r.Citation, r.Source),
                    new UntrustedResearchNoteCitationText(r.Source.Title, r.Citation.Locator))),
            ],
            Sources: [.. sourceRows.Select(r => new ResearchNoteSourceView(r.LinkId, r.Id, new UntrustedResearchNoteSourceText(r.Title)))],
            Repositories: [.. repositoryRows.Select(r => new ResearchNoteRepositoryView(r.LinkId, r.Id, new UntrustedResearchNoteRepositoryText(r.Name)))],
            Notes: [.. noteRows.Select(r => new LinkedResearchNoteView(r.LinkId, r.Id, r.State, r.Date, new UntrustedLinkedResearchNoteText(r.Title)))],
            new UntrustedResearchNoteText(note.Title, note.Text),
            note.IsPrivate);
    }
}

public sealed record NewResearchNote(
    string Title, string? Text = null, string? Date = null, string? State = null, IReadOnlyList<ResearchNoteTarget>? Links = null, bool IsPrivate = false);

public sealed record ResearchNoteEdit(string Title, string? Text = null, string? Date = null, string? State = null, bool? IsPrivate = null);

// The values a change to a research note gives; a value left null keeps what is stored, and a name listed in Clear empties its value.
public sealed record ResearchNotePatch(
    string? Title = null,
    string? Text = null,
    string? Date = null,
    string? State = null,
    IReadOnlyList<string>? Clear = null,
    IReadOnlyList<ResearchNoteTarget>? AddLinks = null,
    IReadOnlyList<Guid>? RemoveLinkIds = null,
    bool? IsPrivate = null);

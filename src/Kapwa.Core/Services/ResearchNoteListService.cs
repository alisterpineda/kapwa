using System.Linq.Expressions;

using Kapwa.Core.Model;
using Kapwa.Core.Reads;

using Microsoft.EntityFrameworkCore;

namespace Kapwa.Core.Services;

// The research notes list: the notes the audience may see, searched by title and text, filtered, sorted and paged in
// Postgres.
public class ResearchNoteListService(KapwaDbContext db, ReadAudience audience)
{
    public async Task<ResearchNoteTableResult> ListAsync(Actor actor, ResearchNoteListQuery query, CancellationToken ct)
    {
        AudienceRules rules = await audience.ForAsync(actor, ct);
        IQueryable<ResearchNote> matching = Matching(rules, db.ResearchNotes.AsNoTracking(), query);

        int total = await matching.CountAsync(ct);
        long skip = (long)(query.Page - 1) * query.PageSize;
        List<ResearchNote> page = skip >= total
            ? []
            : await Ordered(matching, query).Skip((int)skip).Take(query.PageSize).ToListAsync(ct);

        Guid[] noteIds = page.Select(n => n.Id).ToArray();
        List<ResearchNoteLink> links = await db.ResearchNoteLinks.AsNoTracking()
            .Where(l => noteIds.Contains(l.NoteId) && (l.FactId != null || l.RelationshipId != null))
            .OrderBy(l => l.CreatedAt)
            .ThenBy(l => l.Id)
            .ToListAsync(ct);
        ILookup<Guid, ResearchNoteLink> linksOf = links.ToLookup(l => l.NoteId);
        HashSet<Guid> dropped = await DroppedFactsAsync(rules, links, ct);

        List<ResearchNoteTableItem> items = [.. page.Select(n => new ResearchNoteTableItem(
            n.Id,
            n.State,
            n.Date,
            n.CreatedAt,
            [.. linksOf[n.Id].Where(l => l.FactId != null).Select(l => l.FactId!.Value).Where(id => !dropped.Contains(id))],
            [.. linksOf[n.Id].Where(l => l.RelationshipId != null).Select(l => l.RelationshipId!.Value)],
            new UntrustedResearchNoteTableText(n.Title),
            n.IsPrivate))];

        return new ResearchNoteTableResult(items, total, query.Page, query.PageSize);
    }

    // The linked facts a note's own read leaves out for this audience.
    private async Task<HashSet<Guid>> DroppedFactsAsync(AudienceRules rules, List<ResearchNoteLink> links, CancellationToken ct)
    {
        if (!rules.Masks)
        {
            return [];
        }

        Guid[] factIds = links.Where(l => l.FactId != null).Select(l => l.FactId!.Value).Distinct().ToArray();
        List<FactParticipant> participants = await db.FactParticipants.AsNoTracking().Where(p => factIds.Contains(p.FactId)).ToListAsync(ct);

        return
        [
            .. participants.GroupBy(p => p.FactId)
                .Where(g => rules.ShareOf(g.Select(p => (p.PersonId, p.Role))) == FactShare.Dropped)
                .Select(g => g.Key),
        ];
    }

    private IQueryable<ResearchNote> Matching(AudienceRules rules, IQueryable<ResearchNote> notes, ResearchNoteListQuery query)
    {
        if (query.Text is not null)
        {
            string normalized = ListRules.NormalizeQuery(query.Text);
            notes = notes.Where(n => n.SearchText.Contains(normalized));
        }

        if (query.States is { Count: > 0 } states)
        {
            string[] wanted = [.. states];
            bool stateless = wanted.Contains(ResearchNoteListQuery.NoState);
            notes = notes.Where(n => n.State == null ? stateless : wanted.Contains(n.State));
        }

        // A note is about a person when it links to them, to a fact they are on or to a relationship with them at either end.
        // A living person the audience does not see in full has none, so that their page lists no notes.
        if (query.PersonId is { } personId)
        {
            Guid[] people = rules.LivingIds.Contains(personId) ? [] : [personId];
            IQueryable<ResearchNoteLink> about = ReadQueries.ResearchNoteLinksAbout(db, people);
            notes = notes.Where(n => about.Any(l => l.NoteId == n.Id));
        }

        // The other filters match only links to the record itself: a source's do not include links to its citations. A citation or
        // source the reader may not see matches no note.
        if (query.CitationId is { } citationId)
        {
            IQueryable<Citation> shown = ReadQueries.ShownCitations(db);
            notes = notes.Where(n => db.ResearchNoteLinks.Any(l => l.NoteId == n.Id && l.CitationId == citationId)
                && shown.Any(c => c.Id == citationId));
        }

        if (query.SourceId is { } sourceId)
        {
            notes = notes.Where(n => db.ResearchNoteLinks.Any(l => l.NoteId == n.Id && l.SourceId == sourceId)
                && db.Sources.Any(s => s.Id == sourceId));
        }

        if (query.RepositoryId is { } repositoryId)
        {
            notes = notes.Where(n => db.ResearchNoteLinks.Any(l => l.NoteId == n.Id && l.RepositoryId == repositoryId));
        }

        return notes;
    }

    private static IQueryable<ResearchNote> Ordered(IQueryable<ResearchNote> notes, ResearchNoteListQuery query)
    {
        bool descending = query.Descending;
        IOrderedQueryable<ResearchNote> By<T>(
            Expression<Func<ResearchNote, T>> value, Expression<Func<ResearchNote, bool>>? missing = null) =>
            ListQuery.OrderBy(notes, descending, value, missing, n => n.CreatedAt, n => n.Id);

        return query.Sort switch
        {
            ResearchNoteListQuery.ByAdded => ListQuery.OrderByAdded(notes, descending, n => n.CreatedAt, n => n.Id),
            ResearchNoteListQuery.ByTitle => By(n => n.Title),
            _ => By(n => n.SortDate, n => n.SortDate == null),
        };
    }
}

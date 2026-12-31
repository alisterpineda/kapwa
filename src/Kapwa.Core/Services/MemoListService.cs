using System.Linq.Expressions;

using Kapwa.Core.Model;
using Kapwa.Core.Reads;

using Microsoft.EntityFrameworkCore;

namespace Kapwa.Core.Services;

// The memos list: the memos the audience may see, searched by title and text, filtered, sorted and paged in
// Postgres.
public class MemoListService(KapwaDbContext db, ReadAudience audience)
{
    public async Task<MemoTableResult> ListAsync(Actor actor, MemoListQuery query, CancellationToken ct)
    {
        AudienceRules rules = await audience.ForAsync(actor, ct);
        IQueryable<Memo> matching = Matching(rules, db.Memos.AsNoTracking(), query);

        int total = await matching.CountAsync(ct);
        long skip = (long)(query.Page - 1) * query.PageSize;
        List<Memo> page = skip >= total
            ? []
            : await Ordered(matching, query).Skip((int)skip).Take(query.PageSize).ToListAsync(ct);

        Guid[] memoIds = page.Select(m => m.Id).ToArray();
        List<MemoLink> links = await db.MemoLinks.AsNoTracking()
            .Where(l => memoIds.Contains(l.MemoId) && (l.PersonId != null || l.FactId != null || l.RelationshipId != null))
            .OrderBy(l => l.CreatedAt)
            .ThenBy(l => l.Id)
            .ToListAsync(ct);
        ILookup<Guid, MemoLink> linksOf = links.ToLookup(l => l.MemoId);
        HashSet<Guid> dropped = await DroppedFactsAsync(rules, links, ct);
        Dictionary<Guid, RelatedPersonView> people = await PeopleAsync(rules, links, ct);

        List<MemoTableItem> items = [.. page.Select(m => new MemoTableItem(
            m.Id,
            m.State,
            m.Date,
            m.CreatedAt,
            [.. linksOf[m.Id].Where(l => l.PersonId != null).Select(l => people[l.PersonId!.Value])],
            [.. linksOf[m.Id].Where(l => l.FactId != null).Select(l => l.FactId!.Value).Where(id => !dropped.Contains(id))],
            [.. linksOf[m.Id].Where(l => l.RelationshipId != null).Select(l => l.RelationshipId!.Value)],
            new UntrustedMemoTableText(m.Title),
            m.IsPrivate))];

        return new MemoTableResult(items, total, query.Page, query.PageSize);
    }

    // The linked people as this audience may see them, by ID.
    private async Task<Dictionary<Guid, RelatedPersonView>> PeopleAsync(AudienceRules rules, List<MemoLink> links, CancellationToken ct)
    {
        Dictionary<Guid, RelatedPersonView> people = await ReadQueries.RelatedPeopleAsync(
            db, links.Where(l => l.PersonId != null).Select(l => l.PersonId!.Value), ct);
        return people.ToDictionary(p => p.Key, p => MaskingReadProjection.MaskRelated(rules, p.Value));
    }

    // The linked facts a memo's own read leaves out for this audience.
    private async Task<HashSet<Guid>> DroppedFactsAsync(AudienceRules rules, List<MemoLink> links, CancellationToken ct)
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

    private IQueryable<Memo> Matching(AudienceRules rules, IQueryable<Memo> memos, MemoListQuery query)
    {
        if (query.Text is not null)
        {
            string normalized = ListRules.NormalizeQuery(query.Text);
            memos = memos.Where(m => m.SearchText.Contains(normalized));
        }

        if (query.States is { Count: > 0 } states)
        {
            string[] wanted = [.. states];
            bool stateless = wanted.Contains(MemoListQuery.NoState);
            memos = memos.Where(m => m.State == null ? stateless : wanted.Contains(m.State));
        }

        // A memo is about a person when it links to them, to a fact they are on or to a relationship with them at either end.
        // A living person the audience does not see in full has none, so that their page lists no memos.
        if (query.PersonId is { } personId)
        {
            Guid[] people = rules.LivingIds.Contains(personId) ? [] : [personId];
            IQueryable<MemoLink> about = ReadQueries.MemoLinksAbout(db, people);
            memos = memos.Where(m => about.Any(l => l.MemoId == m.Id));
        }

        // The other filters match only links to the record itself: a source's do not include links to its citations. A citation or
        // source the reader may not see matches no memo.
        if (query.CitationId is { } citationId)
        {
            IQueryable<Citation> shown = ReadQueries.ShownCitations(db);
            memos = memos.Where(m => db.MemoLinks.Any(l => l.MemoId == m.Id && l.CitationId == citationId)
                && shown.Any(c => c.Id == citationId));
        }

        if (query.SourceId is { } sourceId)
        {
            memos = memos.Where(m => db.MemoLinks.Any(l => l.MemoId == m.Id && l.SourceId == sourceId)
                && db.Sources.Any(s => s.Id == sourceId));
        }

        if (query.RepositoryId is { } repositoryId)
        {
            memos = memos.Where(m => db.MemoLinks.Any(l => l.MemoId == m.Id && l.RepositoryId == repositoryId));
        }

        return memos;
    }

    private static IQueryable<Memo> Ordered(IQueryable<Memo> memos, MemoListQuery query)
    {
        bool descending = query.Descending;
        IOrderedQueryable<Memo> By<T>(
            Expression<Func<Memo, T>> value, Expression<Func<Memo, bool>>? missing = null) =>
            ListQuery.OrderBy(memos, descending, value, missing, m => m.CreatedAt, m => m.Id);

        return query.Sort switch
        {
            MemoListQuery.ByAdded => ListQuery.OrderByAdded(memos, descending, m => m.CreatedAt, m => m.Id),
            MemoListQuery.ByTitle => By(m => m.Title),
            _ => By(m => m.SortDate, m => m.SortDate == null),
        };
    }
}

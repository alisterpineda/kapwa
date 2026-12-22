using Kapwa.Core.Model;
using Kapwa.Core.Reads;

using Microsoft.EntityFrameworkCore;

namespace Kapwa.Core.Services;

// The lists the browser starts from: the citations, persons, places, sources and repositories of the tree, newest first.
public class BrowseService(KapwaDbContext db, IReadProjection projection, ReadAudience audience, TimeProvider clock)
{
    // The citations a normalised query finds: those whose source title or one of whose names contains it, or whose
    // transcription or one of whose translations does. A name linked to one of the protected people does not count, since
    // the audience sees it masked or not at all, and a masked citation's texts are not searched, as they are not shown.
    internal static IQueryable<Citation> Matching(KapwaDbContext db, string normalized, Guid[] citationsProtectedPersonIds, Guid[] maskedCitationIds)
    {
        IQueryable<Guid> byText = MatchingByText(db, normalized, maskedCitationIds);
        return db.Citations.AsNoTracking().Where(c =>
            db.Sources.Any(s => s.Id == c.SourceId && s.SearchText.Contains(normalized))
            || db.CitationNames.Any(n => n.CitationId == c.Id && n.SearchText.Contains(normalized)
                && (n.PersonId == null || !citationsProtectedPersonIds.Contains(n.PersonId.Value)))
            || byText.Contains(c.Id));
    }

    // The IDs of the citations whose transcription or one of whose translations contains a normalised query, leaving out
    // the masked ones.
    internal static IQueryable<Guid> MatchingByText(KapwaDbContext db, string normalized, Guid[] maskedCitationIds) =>
        db.Citations
            .Where(c => !maskedCitationIds.Contains(c.Id)
                && (c.TranscriptionSearchText.Contains(normalized)
                    || db.CitationTranslations.Any(t => t.CitationId == c.Id && t.SearchText.Contains(normalized))))
            .Select(c => c.Id);

    // The newest citations, or with a query the newest citations whose source title, one of whose names, or whose texts contain it;
    // with a person, only those with a name linked to that person.
    public async Task<CitationListResult> CitationsAsync(Actor actor, string? query, int limit, CancellationToken ct, Guid? personId = null)
    {
        ListRules.CheckLimit(limit);
        string? normalized = query is null ? null : ListRules.NormalizeQuery(query);
        AudienceRules rules = await audience.ForAsync(actor, ct);
        if (personId is { } named && rules.IsHidden(named))
        {
            return projection.Project(rules, new CitationListResult([], false))!;
        }

        var citations =
            from c in normalized is null ? db.Citations.AsNoTracking() : Matching(db, normalized, [.. rules.CitationsProtectedIds], [.. rules.MaskedCitationIds])
            join s in db.Sources on c.SourceId equals s.Id
            select new { Citation = c, Source = s };

        if (personId is { } person)
        {
            citations = citations.Where(e => db.CitationNames.Any(n => n.CitationId == e.Citation.Id && n.PersonId == person));
        }

        // A UUIDv7 sorts by when it was made, which breaks ties between citations created in the same instant.
        var rows = await citations
            .OrderByDescending(e => e.Citation.CreatedAt)
            .ThenByDescending(e => e.Citation.Id)
            .Take(limit + 1)
            .ToListAsync(ct);
        bool truncated = rows.Count > limit;
        rows = rows.Take(limit).ToList();

        Guid[] citationIds = rows.Select(r => r.Citation.Id).ToArray();
        IQueryable<CitationName> names = db.CitationNames.Where(n => citationIds.Contains(n.CitationId));
        ILookup<Guid, string> namesByCitation = await ReadQueries.NamesByCitationAsync(names, rules, ct);
        ILookup<Guid, Guid> personsByCitation = await ReadQueries.PersonsByCitationAsync(names, ct);

        List<CitationListItem> items = rows.Select(r => CitationRow(r.Citation, r.Source, namesByCitation, personsByCitation)).ToList();
        return projection.Project(rules, new CitationListResult(items, truncated))!;
    }

    // One source with every citation entered under it, in register order.
    public async Task<SourcePageView?> SourceAsync(Actor actor, Guid sourceId, CancellationToken ct)
    {
        AudienceRules rules = await audience.ForAsync(actor, ct);
        Source? source = await db.Sources.AsNoTracking().FirstOrDefaultAsync(s => s.Id == sourceId, ct);
        if (source is null)
        {
            return null;
        }

        // A masked citation's date is withheld, so it sorts as undated.
        List<Citation> citations = await db.Citations.AsNoTracking().Where(c => c.SourceId == sourceId).ToListAsync(ct);
        citations.Sort((a, b) => RegisterOrder.Compare(source, c => rules.CitationMasked(c.Id), a, b));

        // Filtered by the source, not by a list of citation IDs, since a source's citations have no cap.
        IQueryable<CitationName> names = db.CitationNames.Where(n => db.Citations.Any(c => c.Id == n.CitationId && c.SourceId == sourceId));
        ILookup<Guid, string> namesByCitation = await ReadQueries.NamesByCitationAsync(names, rules, ct);
        ILookup<Guid, Guid> personsByCitation = await ReadQueries.PersonsByCitationAsync(names, ct);

        List<CitationListItem> items = citations.Select(c => CitationRow(c, source, namesByCitation, personsByCitation)).ToList();
        return projection.Project(
            rules,
            new SourcePageView(source.Id, source.Version, ReadQueries.ViewDate(source), new UntrustedSourceText(source.Title, source.Notes), await ReadQueries.HoldingsOfAsync(db, source.Id, ct), await ReadQueries.SourceFilesOfAsync(db, source.Id, ct), items, source.IsPrivate));
    }

    private static CitationListItem CitationRow(
        Citation citation, Source source, ILookup<Guid, string> namesByCitation, ILookup<Guid, Guid> personsByCitation) =>
        new(
            citation.Id,
            citation.SourceId,
            citation.CreatedAt,
            ReadQueries.RecordDate(citation, source),
            personsByCitation[citation.Id].ToList(),
            new UntrustedCitationListText(
                source.Title,
                citation.Locator,
                namesByCitation[citation.Id].Take(ReadQueries.NamesPerCitation).ToList()),
            citation.IsPrivate || source.IsPrivate);

    // The persons added last, each with their preferred name.
    public async Task<SearchResult> RecentPersonsAsync(Actor actor, int limit, CancellationToken ct)
    {
        // Hidden people are left out in the query, so they never count toward the limit.
        Guid[] hidden = [.. (await audience.ForAsync(actor, ct)).HiddenIds];
        IQueryable<SearchHit> newestFirst =
            from p in db.Persons.AsNoTracking()
            where !hidden.Contains(p.Id)
            let first = db.PersonNames.Where(n => n.PersonId == p.Id).OrderBy(n => n.Order).ThenBy(n => n.Id).FirstOrDefault()
            orderby p.CreatedAt descending, p.Id descending
            select new SearchHit(p.Id, p.Sex, null, new UntrustedSearchHit(first == null ? null : first.NameAsWritten, null, null));
        return await RecentAsync(
            actor,
            "person",
            async take =>
            {
                List<SearchHit> hits = await newestFirst.Take(take).ToListAsync(ct);
                DateOnly today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
                Dictionary<Guid, LifeStatusView> statuses = await ReadQueries.LifeStatusesAsync(db, hits.Select(h => h.Id).ToArray(), today, ct);
                return hits.Select(h => h with { LifeStatus = statuses.GetValueOrDefault(h.Id) }).ToList();
            },
            limit,
            ct);
    }

    // The first rows that a loader gives newest first, asked for one past the limit to tell whether there are more.
    private async Task<SearchResult> RecentAsync(Actor actor, string kind, Func<int, Task<List<SearchHit>>> loadNewestFirst, int limit, CancellationToken ct)
    {
        ListRules.CheckLimit(limit);
        // A UUIDv7 sorts by when it was made, which breaks ties between records created in the same instant.
        List<SearchHit> hits = await loadNewestFirst(limit + 1);
        return projection.Project(await audience.ForAsync(actor, ct), new SearchResult(kind, hits.Take(limit).ToList(), hits.Count > limit))!;
    }
}
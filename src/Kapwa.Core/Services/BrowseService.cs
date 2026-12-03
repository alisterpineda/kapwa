using Kapwa.Core.Reads;

using Microsoft.EntityFrameworkCore;

namespace Kapwa.Core.Services;

// The lists the browser starts from: the entries and the persons of the tree, newest first.
public class BrowseService(KapwaDbContext db, IReadProjection projection)
{
    // The names shown with each entry, in the order the entry writes them.
    public const int NamesPerEntry = 4;

    // The newest entries, or with a query the newest entries whose source title or one of whose names contains it.
    public async Task<EntryListResult> EntriesAsync(Actor actor, string? query, int limit, CancellationToken ct)
    {
        ListRules.CheckLimit(limit);
        string? normalized = query is null ? null : ListRules.NormalizeQuery(query);

        var entries =
            from c in db.Citations.AsNoTracking()
            join s in db.Sources on c.SourceId equals s.Id
            select new { Citation = c, SourceTitle = s.Title, SourceSearchText = s.SearchText };
        if (normalized is not null)
        {
            entries = entries.Where(e =>
                e.SourceSearchText.Contains(normalized)
                || db.EntryNames.Any(n => n.CitationId == e.Citation.Id && n.SearchText.Contains(normalized)));
        }

        // A UUIDv7 sorts by when it was made, which breaks ties between entries created in the same instant.
        var rows = await entries
            .OrderByDescending(e => e.Citation.CreatedAt)
            .ThenByDescending(e => e.Citation.Id)
            .Take(limit + 1)
            .ToListAsync(ct);
        bool truncated = rows.Count > limit;
        rows = rows.Take(limit).ToList();

        Guid[] citationIds = rows.Select(r => r.Citation.Id).ToArray();
        var names = await db.EntryNames.AsNoTracking()
            .Where(n => citationIds.Contains(n.CitationId) && n.NameAsWritten != null)
            .OrderBy(n => n.Position)
            .ThenBy(n => n.Id)
            .Select(n => new { n.CitationId, n.NameAsWritten })
            .ToListAsync(ct);
        ILookup<Guid, string> namesByCitation = names.ToLookup(n => n.CitationId, n => n.NameAsWritten!);

        List<EntryListItem> items = rows
            .Select(r => new EntryListItem(
                r.Citation.Id,
                r.Citation.SourceId,
                r.Citation.FolioSide,
                r.Citation.CreatedAt,
                new UntrustedEntryListText(
                    r.SourceTitle,
                    r.Citation.Book,
                    r.Citation.Folio,
                    r.Citation.EntryNumber,
                    r.Citation.Film,
                    r.Citation.ImageNumber,
                    namesByCitation[r.Citation.Id].Take(NamesPerEntry).ToList())))
            .ToList();
        return projection.Project(actor, new EntryListResult(items, truncated));
    }

    // The persons added last, each with their preferred name.
    public async Task<SearchResult> RecentPersonsAsync(Actor actor, int limit, CancellationToken ct)
    {
        ListRules.CheckLimit(limit);
        var rows = await (
            from p in db.Persons.AsNoTracking()
            let first = db.PersonNames.Where(n => n.PersonId == p.Id).OrderBy(n => n.Order).ThenBy(n => n.Id).FirstOrDefault()
            orderby p.CreatedAt descending, p.Id descending
            select new { p.Id, p.Sex, p.LivingStatus, NameAsWritten = first == null ? null : first.NameAsWritten })
            .Take(limit + 1)
            .ToListAsync(ct);
        List<SearchHit> hits = rows
            .Take(limit)
            .Select(r => new SearchHit(r.Id, r.Sex, r.LivingStatus, null, new UntrustedSearchHit(r.NameAsWritten)))
            .ToList();
        return projection.Project(actor, new SearchResult("person", hits, rows.Count > limit));
    }
}

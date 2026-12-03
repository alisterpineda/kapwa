using Kapwa.Core.Model;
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
        ILookup<Guid, string> namesByCitation = await NamesByCitationAsync(
            db.EntryNames.Where(n => citationIds.Contains(n.CitationId)), ct);

        List<EntryListItem> items = rows.Select(r => EntryRow(r.Citation, r.SourceTitle, namesByCitation)).ToList();
        return projection.Project(actor, new EntryListResult(items, truncated));
    }

    // One source with every entry entered under it, in register order.
    public async Task<SourcePageView?> SourceAsync(Actor actor, Guid sourceId, CancellationToken ct)
    {
        Source? source = await db.Sources.AsNoTracking().FirstOrDefaultAsync(s => s.Id == sourceId, ct);
        if (source is null)
        {
            return null;
        }

        string? repositoryName = source.RepositoryId is { } repositoryId
            ? await db.Repositories.AsNoTracking().Where(r => r.Id == repositoryId).Select(r => r.Name).FirstOrDefaultAsync(ct)
            : null;

        List<Citation> citations = await db.Citations.AsNoTracking().Where(c => c.SourceId == sourceId).ToListAsync(ct);
        citations.Sort(RegisterOrder.Compare);

        // Filtered by the source, not by a list of entry IDs, since a source's entries have no cap.
        ILookup<Guid, string> namesByCitation = await NamesByCitationAsync(
            db.EntryNames.Where(n => db.Citations.Any(c => c.Id == n.CitationId && c.SourceId == sourceId)), ct);

        List<EntryListItem> entries = citations.Select(c => EntryRow(c, source.Title, namesByCitation)).ToList();
        return projection.Project(
            actor,
            new SourcePageView(source.Id, source.Version, source.DerivedFromSourceId, new UntrustedSourceText(source.Title, repositoryName, source.Notes), entries));
    }

    // The names the given entry names write, by entry, in the order each entry writes them.
    private static async Task<ILookup<Guid, string>> NamesByCitationAsync(IQueryable<EntryName> entryNames, CancellationToken ct)
    {
        var names = await entryNames.AsNoTracking()
            .Where(n => n.NameAsWritten != null)
            .OrderBy(n => n.Position)
            .ThenBy(n => n.Id)
            .Select(n => new { n.CitationId, n.NameAsWritten })
            .ToListAsync(ct);
        return names.ToLookup(n => n.CitationId, n => n.NameAsWritten!);
    }

    private static EntryListItem EntryRow(Citation citation, string sourceTitle, ILookup<Guid, string> namesByCitation) =>
        new(
            citation.Id,
            citation.SourceId,
            citation.FolioSide,
            citation.CreatedAt,
            new UntrustedEntryListText(
                sourceTitle,
                citation.Book,
                citation.Folio,
                citation.EntryNumber,
                citation.Film,
                citation.ImageNumber,
                namesByCitation[citation.Id].Take(NamesPerEntry).ToList()));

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

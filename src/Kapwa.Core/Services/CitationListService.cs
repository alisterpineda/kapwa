using System.Linq.Expressions;

using Kapwa.Core.Model;
using Kapwa.Core.Reads;

using Microsoft.EntityFrameworkCore;

namespace Kapwa.Core.Services;

// The citations list: every live citation, searched by source title, locator, names or text, filtered, sorted and
// paged in the database. What an audience may not read is left out by the context's filters.
public class CitationListService(KapwaDbContext db, ReadAudience audience)
{
    private const string SearchFacet = "q";
    private const string SourceFacet = "source";
    private const string RepositoryFacet = "repository";

    public async Task<CitationTableResult> ListAsync(Actor actor, CitationListQuery query, CancellationToken ct)
    {
        Listing listing = await ListingAsync(actor, query, ct);
        IQueryable<Row> matching = listing.Matching();
        int total = await matching.CountAsync(ct);

        long skip = (long)(query.Page - 1) * query.PageSize;
        List<Guid> pageIds = skip >= total
            ? []
            : await Ordered(matching, query).Skip((int)skip).Take(query.PageSize).Select(r => r.Id).ToListAsync(ct);

        if (pageIds.Count == 0)
        {
            return new CitationTableResult([], total, query.Page, query.PageSize);
        }

        Dictionary<Guid, PageRow> shown = await Rows([.. pageIds])
            .Select(r => new PageRow
            {
                Id = r.Id,
                SourceId = r.SourceId,
                SourceTitle = r.SourceTitle,
                Locator = r.Locator,
                NameCount = r.NameCount,
                UnlinkedCount = r.UnlinkedCount,
                ImageCount = r.ImageCount,
                CreatedAt = r.CreatedAt,
                IsPrivate = r.IsPrivate,
            })
            .ToDictionaryAsync(r => r.Id, ct);

        Dictionary<Guid, DateView?> dates = (await (
            from c in db.Citations.AsNoTracking()
            join s in db.Sources.AsNoTracking() on c.SourceId equals s.Id
            where pageIds.Contains(c.Id)
            select new { Citation = c, Source = s })
            .ToListAsync(ct))
            .ToDictionary(x => x.Citation.Id, x => ReadQueries.RecordDate(x.Citation, x.Source));

        IQueryable<CitationName> pageNames = db.CitationNames.AsNoTracking().Where(n => pageIds.Contains(n.CitationId));
        ILookup<Guid, string> namesByCitation = await ReadQueries.NamesByCitationAsync(pageNames, ct);

        List<CitationTableItem> items = [.. pageIds.Select(id =>
        {
            PageRow row = shown[id];
            return new CitationTableItem(
                row.Id,
                row.SourceId,
                dates.GetValueOrDefault(row.Id),
                row.NameCount,
                row.UnlinkedCount,
                row.ImageCount,
                row.CreatedAt,
                new UntrustedCitationTableText(
                    row.SourceTitle,
                    row.Locator,
                    namesByCitation[row.Id].Take(ReadQueries.NamesPerCitation).ToList()),
                row.IsPrivate);
        })];

        return new CitationTableResult(items, total, query.Page, query.PageSize);
    }

    // The sources a source filter can pick from under every other filter, narrowed by find, most common first.
    public async Task<ListOptionsResult> SourcesAsync(Actor actor, CitationListQuery query, string? find, CancellationToken ct)
    {
        Listing listing = await ListingAsync(actor, query, ct);
        string? normalized = find is null ? null : TextNormalizer.Normalize(find);
        var options = await (
            from r in listing.Matching(SourceFacet)
            join s in db.Sources.AsNoTracking() on r.SourceId equals s.Id
            where normalized == null || s.SearchText.Contains(normalized)
            select new { s.Id, s.Title })
            .GroupBy(x => new { x.Id, x.Title })
            .Select(g => new { g.Key.Id, g.Key.Title, Count = g.Count() })
            .OrderByDescending(o => o.Count)
            .ThenBy(o => o.Title)
            .ThenBy(o => o.Id)
            .Take(ListQuery.OptionLimit)
            .ToListAsync(ct);

        return new ListOptionsResult([.. options.Select(o => new ListOption(o.Id, o.Count, new UntrustedListOption(o.Title)))]);
    }

    // The repositories a repository filter can pick from (via citation copies) under every other filter, narrowed by find.
    public async Task<ListOptionsResult> RepositoriesAsync(Actor actor, CitationListQuery query, string? find, CancellationToken ct)
    {
        Listing listing = await ListingAsync(actor, query, ct);
        string? normalized = find is null ? null : TextNormalizer.Normalize(find);
        var options = await (
            from r in listing.Matching(RepositoryFacet)
            join ch in db.CitationHoldings.AsNoTracking() on r.Id equals ch.CitationId
            join h in db.Holdings.AsNoTracking() on ch.HoldingId equals h.Id
            join repo in db.Repositories.AsNoTracking() on h.RepositoryId equals repo.Id
            where normalized == null || repo.SearchText.Contains(normalized)
            select new { CitationId = r.Id, repo.Id, repo.Name })
            .GroupBy(x => new { x.Id, x.Name })
            .Select(g => new { g.Key.Id, g.Key.Name, Count = g.Select(x => x.CitationId).Distinct().Count() })
            .OrderByDescending(o => o.Count)
            .ThenBy(o => o.Name)
            .ThenBy(o => o.Id)
            .Take(ListQuery.OptionLimit)
            .ToListAsync(ct);

        return new ListOptionsResult([.. options.Select(o => new ListOption(o.Id, o.Count, new UntrustedListOption(o.Name)))]);
    }

    private async Task<Listing> ListingAsync(Actor actor, CitationListQuery query, CancellationToken ct)
    {
        // Called before the first query, since it sets whether the context leaves out private records.
        await audience.ForAsync(actor, ct);
        Listing listing = new(Rows());

        if (query.Text is not null)
        {
            string normalized = ListRules.NormalizeQuery(query.Text);
            string like = $"%{ListQuery.EscapeLike(query.Text.Trim())}%";
            listing.Filters.Add((SearchFacet, Found(normalized, like)));
        }

        if (query.Sources is { Count: > 0 } sources)
        {
            Guid[] wanted = [.. sources];
            listing.Filters.Add((SourceFacet, r => wanted.Contains(r.SourceId)));
        }

        if (query.NotSources is { Count: > 0 } notSources)
        {
            Guid[] excluded = [.. notSources];
            listing.Filters.Add((SourceFacet, r => !excluded.Contains(r.SourceId)));
        }

        if (query.Repositories is { Count: > 0 } repositories)
        {
            Guid[] wanted = [.. repositories];
            IQueryable<Guid> matchingCitations =
                from ch in db.CitationHoldings
                join h in db.Holdings on ch.HoldingId equals h.Id
                where wanted.Contains(h.RepositoryId)
                select ch.CitationId;
            listing.Filters.Add((RepositoryFacet, r => matchingCitations.Contains(r.Id)));
        }

        if (query.NotRepositories is { Count: > 0 } notRepositories)
        {
            Guid[] excluded = [.. notRepositories];
            IQueryable<Guid> excludedCitations =
                from ch in db.CitationHoldings
                join h in db.Holdings on ch.HoldingId equals h.Id
                where excluded.Contains(h.RepositoryId)
                select ch.CitationId;
            listing.Filters.Add((RepositoryFacet, r => !excludedCitations.Contains(r.Id)));
        }

        if (query.RecordDate is { } recordDate)
        {
            listing.Filters.Add(("date", ListQuery.Compose<Row, int?>(r => r.RecordYear, recordDate.Keeps())));
        }

        if (query.HasUnlinked is { } hasUnlinked)
        {
            listing.Filters.Add(("unlinked", r => hasUnlinked ? r.UnlinkedCount > 0 : r.UnlinkedCount == 0));
        }

        if (query.HasImages is { } hasImages)
        {
            listing.Filters.Add(("images", r => hasImages ? r.ImageCount > 0 : r.ImageCount == 0));
        }

        return listing;
    }

    private IQueryable<Row> Rows(Guid[]? only = null)
    {
        IQueryable<Citation> citations = db.Citations.AsNoTracking();
        IQueryable<CitationName> names = db.CitationNames.AsNoTracking();
        IQueryable<CitationImage> images = db.CitationImages.AsNoTracking();
        if (only is not null)
        {
            citations = citations.Where(c => only.Contains(c.Id));
            names = names.Where(n => only.Contains(n.CitationId));
            images = images.Where(i => only.Contains(i.CitationId));
        }

        var nameCounts = names
            .GroupBy(n => n.CitationId)
            .Select(g => new
            {
                CitationId = g.Key,
                Total = g.Count(),
                Unlinked = g.Count(n => n.PersonId == null),
            });

        var imageCounts = images
            .GroupBy(i => i.CitationId)
            .Select(g => new { CitationId = g.Key, Count = g.Count() });

        return
            from c in citations
            join s in db.Sources.AsNoTracking() on c.SourceId equals s.Id
            join nc in nameCounts on c.Id equals nc.CitationId into namesFound
            from nc in namesFound.DefaultIfEmpty()
            join ic in imageCounts on c.Id equals ic.CitationId into imagesFound
            from ic in imagesFound.DefaultIfEmpty()
            let recordSortDate = c.SortDate ?? s.SortDate
            select new Row
            {
                Id = c.Id,
                SourceId = s.Id,
                SourceTitle = s.Title,
                SourceSearchText = s.SearchText,
                Locator = c.Locator,
                RecordSortDate = recordSortDate,
                RecordYear = recordSortDate != null ? recordSortDate.Value.Year : null,
                NameCount = (int?)nc.Total ?? 0,
                UnlinkedCount = (int?)nc.Unlinked ?? 0,
                ImageCount = (int?)ic.Count ?? 0,
                CreatedAt = c.CreatedAt,
                IsPrivate = c.IsPrivate || s.IsPrivate,
            };
    }

    // Matches source title, locator, any citation name, or the transcription or a translation.
    private Expression<Func<Row, bool>> Found(string normalized, string like)
    {
        IQueryable<Guid> byText = BrowseService.MatchingByText(db, normalized);
        IQueryable<Guid> byName = db.CitationNames
            .Where(n => n.SearchText.Contains(normalized))
            .Select(n => n.CitationId);

        return r => r.SourceSearchText.Contains(normalized)
            || (r.Locator != null && EF.Functions.ILike(r.Locator, like, "\\"))
            || byName.Contains(r.Id)
            || byText.Contains(r.Id);
    }

    private static IQueryable<Row> Ordered(IQueryable<Row> rows, CitationListQuery query)
    {
        bool descending = query.Descending;
        IOrderedQueryable<Row> By<T>(Expression<Func<Row, T>> value, Expression<Func<Row, bool>>? missing = null) =>
            ListQuery.OrderBy(rows, descending, value, missing, r => r.CreatedAt, r => r.Id);

        return query.Sort switch
        {
            CitationListQuery.ByAdded => ListQuery.OrderByAdded(rows, descending, r => r.CreatedAt, r => r.Id),
            CitationListQuery.BySource => By(r => r.SourceTitle),
            CitationListQuery.ByLocator => By(r => r.Locator, r => r.Locator == null || r.Locator == ""),
            CitationListQuery.ByDate => By(r => r.RecordSortDate, r => r.RecordSortDate == null),
            CitationListQuery.ByNames => By(r => r.NameCount),
            CitationListQuery.ByUnlinked => By(r => r.UnlinkedCount),
            _ => By(r => r.ImageCount),
        };
    }

    private sealed class Listing(IQueryable<Row> rows)
    {
        private readonly FacetedListing<Row> inner = new(rows);

        public List<(string Facet, Expression<Func<Row, bool>> Keeps)> Filters => inner.Filters;

        public IQueryable<Row> Matching(params string[] leftOut) => inner.Matching(leftOut);
    }

    private sealed class Row
    {
        public Guid Id { get; init; }

        public Guid SourceId { get; init; }

        public string SourceTitle { get; init; } = "";

        public string SourceSearchText { get; init; } = "";

        public string? Locator { get; init; }

        public DateOnly? RecordSortDate { get; init; }

        public int? RecordYear { get; init; }

        public int NameCount { get; init; }

        public int UnlinkedCount { get; init; }

        public int ImageCount { get; init; }

        public DateTimeOffset CreatedAt { get; init; }

        public bool IsPrivate { get; init; }
    }

    private sealed class PageRow
    {
        public Guid Id { get; init; }

        public Guid SourceId { get; init; }

        public string SourceTitle { get; init; } = "";

        public string? Locator { get; init; }

        public int NameCount { get; init; }

        public int UnlinkedCount { get; init; }

        public int ImageCount { get; init; }

        public DateTimeOffset CreatedAt { get; init; }

        public bool IsPrivate { get; init; }
    }
}

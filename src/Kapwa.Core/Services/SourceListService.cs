using System.Linq.Expressions;

using Kapwa.Core.Model;
using Kapwa.Core.Reads;

using Microsoft.EntityFrameworkCore;

namespace Kapwa.Core.Services;

// The sources list: every live source, searched by title, filtered, sorted and paged in Postgres.
// When the audience cannot read source files, file counts are withheld and filtering/sorting by files is refused.
public class SourceListService(KapwaDbContext db, ReadAudience audience)
{
    private const string SearchFacet = "q";
    private const string RepositoryFacet = "repository";

    public async Task<SourceTableResult> ListAsync(Actor actor, SourceListQuery query, CancellationToken ct)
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
            return new SourceTableResult([], total, query.Page, query.PageSize, listing.Rules.ShowsSourceFiles);
        }

        Dictionary<Guid, PageRow> shown = await Rows(listing.Rules, [.. pageIds])
            .Select(r => new PageRow
            {
                Id = r.Id,
                Title = r.Title,
                RepositoryCount = r.RepositoryCount,
                CitationCount = r.CitationCount,
                FileCount = r.FileCount,
                CreatedAt = r.CreatedAt,
                IsPrivate = r.IsPrivate,
            })
            .ToDictionaryAsync(r => r.Id, ct);

        Dictionary<Guid, DateView?> dates = (await db.Sources.AsNoTracking()
            .Where(s => pageIds.Contains(s.Id))
            .ToListAsync(ct))
            .ToDictionary(s => s.Id, ReadQueries.ViewDate);

        List<SourceTableItem> items = [.. pageIds.Select(id =>
        {
            PageRow row = shown[id];
            return new SourceTableItem(
                row.Id,
                dates.GetValueOrDefault(row.Id),
                row.RepositoryCount,
                row.CitationCount,
                row.FileCount,
                row.CreatedAt,
                new UntrustedSourceTableText(row.Title),
                row.IsPrivate);
        })];

        return new SourceTableResult(items, total, query.Page, query.PageSize, listing.Rules.ShowsSourceFiles);
    }

    // The repositories a repository filter can pick from under every other filter, narrowed by find, most common first.
    public async Task<ListOptionsResult> RepositoriesAsync(Actor actor, SourceListQuery query, string? find, CancellationToken ct)
    {
        Listing listing = await ListingAsync(actor, query, ct);
        string? normalized = find is null ? null : TextNormalizer.Normalize(find);
        var options = await (
            from r in listing.Matching(RepositoryFacet)
            join h in db.Holdings.AsNoTracking() on r.Id equals h.SourceId
            join repo in db.Repositories.AsNoTracking() on h.RepositoryId equals repo.Id
            where normalized == null || repo.SearchText.Contains(normalized)
            select new { SourceId = r.Id, repo.Id, repo.Name })
            .GroupBy(x => new { x.Id, x.Name })
            .Select(g => new { g.Key.Id, g.Key.Name, Count = g.Select(x => x.SourceId).Distinct().Count() })
            .OrderByDescending(o => o.Count)
            .ThenBy(o => o.Name)
            .ThenBy(o => o.Id)
            .Take(ListQuery.OptionLimit)
            .ToListAsync(ct);

        return new ListOptionsResult([.. options.Select(o => new ListOption(o.Id, o.Count, new UntrustedListOption(o.Name)))]);
    }

    private async Task<Listing> ListingAsync(Actor actor, SourceListQuery query, CancellationToken ct)
    {
        AudienceRules rules = await audience.ForAsync(actor, ct);
        if (!rules.ShowsSourceFiles && (query.HasFiles is not null || query.Sort == SourceListQuery.ByFiles))
        {
            throw ListQuery.Refused("This audience cannot filter or sort by files.");
        }

        Listing listing = new(Rows(rules), rules);

        if (query.Text is not null)
        {
            string normalized = ListRules.NormalizeQuery(query.Text);
            listing.Filters.Add((SearchFacet, r => r.SearchText.Contains(normalized)));
        }

        if (query.Repositories is { Count: > 0 } repositories)
        {
            Guid[] wanted = [.. repositories];
            IQueryable<Guid> matchingSources = db.Holdings.Where(h => wanted.Contains(h.RepositoryId)).Select(h => h.SourceId);
            listing.Filters.Add((RepositoryFacet, r => matchingSources.Contains(r.Id)));
        }

        if (query.NotRepositories is { Count: > 0 } notRepositories)
        {
            Guid[] excluded = [.. notRepositories];
            IQueryable<Guid> excludedSources = db.Holdings.Where(h => excluded.Contains(h.RepositoryId)).Select(h => h.SourceId);
            listing.Filters.Add((RepositoryFacet, r => !excludedSources.Contains(r.Id)));
        }

        if (query.Date is { } date)
        {
            listing.Filters.Add(("date", ListQuery.Compose<Row, int?>(r => r.Year, date.Keeps())));
        }

        if (query.HasCitations is { } hasCitations)
        {
            listing.Filters.Add(("citations", r => hasCitations ? r.CitationCount > 0 : r.CitationCount == 0));
        }

        if (query.HasFiles is { } hasFiles)
        {
            listing.Filters.Add(("files", r => r.FileCount != null && (hasFiles ? r.FileCount > 0 : r.FileCount == 0)));
        }

        return listing;
    }

    private IQueryable<Row> Rows(AudienceRules rules, Guid[]? only = null)
    {
        bool showFiles = rules.ShowsSourceFiles;
        IQueryable<Source> sources = db.Sources.AsNoTracking();
        IQueryable<Holding> holdings = db.Holdings.AsNoTracking().Where(h => db.Repositories.Any(r => r.Id == h.RepositoryId));
        IQueryable<Citation> citations = db.Citations.AsNoTracking();
        IQueryable<MediaItem> media = db.Media.AsNoTracking();
        if (only is not null)
        {
            sources = sources.Where(s => only.Contains(s.Id));
            holdings = holdings.Where(h => only.Contains(h.SourceId));
            citations = citations.Where(c => only.Contains(c.SourceId));
            media = media.Where(m => only.Contains(m.SourceId));
        }

        var repoCounts = holdings
            .GroupBy(h => h.SourceId)
            .Select(g => new { SourceId = g.Key, Count = g.Select(h => h.RepositoryId).Distinct().Count() });

        var citationCounts = citations
            .GroupBy(c => c.SourceId)
            .Select(g => new { SourceId = g.Key, Count = g.Count() });

        var fileCounts = media
            .GroupBy(m => m.SourceId)
            .Select(g => new { SourceId = g.Key, Count = g.Count() });

        return
            from s in sources
            join rc in repoCounts on s.Id equals rc.SourceId into reposFound
            from rc in reposFound.DefaultIfEmpty()
            join cc in citationCounts on s.Id equals cc.SourceId into citationsFound
            from cc in citationsFound.DefaultIfEmpty()
            join fc in fileCounts on s.Id equals fc.SourceId into filesFound
            from fc in filesFound.DefaultIfEmpty()
            select new Row
            {
                Id = s.Id,
                Title = s.Title,
                SearchText = s.SearchText,
                SortDate = s.SortDate,
                Year = s.SortDate != null ? s.SortDate!.Value.Year : null,
                RepositoryCount = (int?)rc.Count ?? 0,
                CitationCount = (int?)cc.Count ?? 0,
                FileCount = showFiles ? (int?)fc.Count ?? 0 : null,
                CreatedAt = s.CreatedAt,
                IsPrivate = s.IsPrivate,
            };
    }

    private static IQueryable<Row> Ordered(IQueryable<Row> rows, SourceListQuery query)
    {
        bool descending = query.Descending;
        IOrderedQueryable<Row> By<T>(Expression<Func<Row, T>> value, Expression<Func<Row, bool>>? missing = null) =>
            ListQuery.OrderBy(rows, descending, value, missing, r => r.CreatedAt, r => r.Id);

        return query.Sort switch
        {
            SourceListQuery.ByAdded => ListQuery.OrderByAdded(rows, descending, r => r.CreatedAt, r => r.Id),
            SourceListQuery.ByTitle => By(r => r.Title),
            SourceListQuery.ByDate => By(r => r.SortDate, r => r.SortDate == null),
            SourceListQuery.ByRepositories => By(r => r.RepositoryCount),
            SourceListQuery.ByCitations => By(r => r.CitationCount),
            _ => By(r => r.FileCount, r => r.FileCount == null),
        };
    }

    private sealed class Listing(IQueryable<Row> rows, AudienceRules rules)
    {
        private readonly FacetedListing<Row> inner = new(rows);

        public AudienceRules Rules { get; } = rules;

        public List<(string Facet, Expression<Func<Row, bool>> Keeps)> Filters => inner.Filters;

        public IQueryable<Row> Matching(params string[] leftOut) => inner.Matching(leftOut);
    }

    private sealed class Row
    {
        public Guid Id { get; init; }

        public string Title { get; init; } = "";

        public string SearchText { get; init; } = "";

        public DateOnly? SortDate { get; init; }

        public int? Year { get; init; }

        public int RepositoryCount { get; init; }

        public int CitationCount { get; init; }

        public int? FileCount { get; init; }

        public DateTimeOffset CreatedAt { get; init; }

        public bool IsPrivate { get; init; }
    }

    private sealed class PageRow
    {
        public Guid Id { get; init; }

        public string Title { get; init; } = "";

        public int RepositoryCount { get; init; }

        public int CitationCount { get; init; }

        public int? FileCount { get; init; }

        public DateTimeOffset CreatedAt { get; init; }

        public bool IsPrivate { get; init; }
    }
}

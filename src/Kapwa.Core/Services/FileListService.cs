using System.Linq.Expressions;

using Kapwa.Core.Model;
using Kapwa.Core.Reads;

using Microsoft.EntityFrameworkCore;

namespace Kapwa.Core.Services;

// The source files list: every live source file (never citation images), searched by name or original file name,
// filtered by type, repository and source, sorted, counted by type facet and paged in Postgres.
// When the audience cannot read source files, the list and option endpoints return empty.
public class FileListService(KapwaDbContext db, ReadAudience audience)
{
    private const string SearchFacet = "q";
    private const string TypeFacet = "type";
    private const string RepositoryFacet = "repository";
    private const string SourceFacet = "source";

    public async Task<FileTableResult> ListAsync(Actor actor, FileListQuery query, CancellationToken ct)
    {
        AudienceRules rules = await audience.ForAsync(actor, ct);
        if (!rules.ShowsSourceFiles)
        {
            return new FileTableResult([], 0, query.Page, query.PageSize, new FileListFacets(ZeroTypeFacets()));
        }

        FacetedListing<Row> listing = BuildListing(query);
        Tally tally = await TallyAsync(listing, query, ct);
        int total = tally.Total;

        long skip = (long)(query.Page - 1) * query.PageSize;
        List<Row> page = skip >= total
            ? []
            : await Ordered(listing.Matching(), query).Skip((int)skip).Take(query.PageSize).ToListAsync(ct);

        if (page.Count == 0)
        {
            return new FileTableResult([], total, query.Page, query.PageSize, tally.Facets);
        }

        ILookup<Guid, (Guid Id, string Name)> repositoriesOf = await ReadQueries.RepositoriesOfFilesAsync(db, [.. page.Select(r => r.Id)], ct);

        List<FileTableItem> items = [.. page.Select(r =>
        {
            List<(Guid Id, string Name)> repos = [.. repositoriesOf[r.Id]];
            return new FileTableItem(
                r.Id,
                r.SourceId,
                r.ContentType,
                r.ByteSize,
                r.CreatedAt,
                [.. repos.Select(x => x.Id)],
                new UntrustedFileTableText(
                    r.Name,
                    r.OriginalFileName,
                    r.SourceTitle,
                    [.. repos.Select(x => x.Name)]));
        })];

        return new FileTableResult(items, total, query.Page, query.PageSize, tally.Facets);
    }

    public async Task<ListOptionsResult> RepositoriesAsync(Actor actor, FileListQuery query, string? find, CancellationToken ct)
    {
        AudienceRules rules = await audience.ForAsync(actor, ct);
        if (!rules.ShowsSourceFiles)
        {
            return new ListOptionsResult([]);
        }

        FacetedListing<Row> listing = BuildListing(query);
        string? normalized = find is null ? null : TextNormalizer.Normalize(find);
        var options = await (
            from r in listing.Matching(RepositoryFacet)
            join l in db.SourceFileHoldings.AsNoTracking() on r.Id equals l.MediaId
            join h in db.Holdings.AsNoTracking() on l.HoldingId equals h.Id
            join repo in db.Repositories.AsNoTracking() on h.RepositoryId equals repo.Id
            where normalized == null || repo.SearchText.Contains(normalized)
            select new { MediaId = r.Id, repo.Id, repo.Name })
            .GroupBy(x => new { x.Id, x.Name })
            .Select(g => new { g.Key.Id, g.Key.Name, Count = g.Select(x => x.MediaId).Distinct().Count() })
            .OrderByDescending(o => o.Count)
            .ThenBy(o => o.Name)
            .ThenBy(o => o.Id)
            .Take(ListQuery.OptionLimit)
            .ToListAsync(ct);

        return new ListOptionsResult([.. options.Select(o => new ListOption(o.Id, o.Count, new UntrustedListOption(o.Name)))]);
    }

    public async Task<ListOptionsResult> SourcesAsync(Actor actor, FileListQuery query, string? find, CancellationToken ct)
    {
        AudienceRules rules = await audience.ForAsync(actor, ct);
        if (!rules.ShowsSourceFiles)
        {
            return new ListOptionsResult([]);
        }

        FacetedListing<Row> listing = BuildListing(query);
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

    private FacetedListing<Row> BuildListing(FileListQuery query)
    {
        FacetedListing<Row> listing = new(Rows());

        if (query.Text is not null)
        {
            string normalized = ListRules.NormalizeQuery(query.Text);
            listing.Filters.Add((SearchFacet, r => r.SearchText.Contains(normalized)));
        }

        if (query.Types is { Count: > 0 } types)
        {
            string[] wanted = [.. types];
            listing.Filters.Add((TypeFacet, r => wanted.Contains(r.TypeKey)));
        }

        if (query.Repositories is { Count: > 0 } repositories)
        {
            Guid[] wanted = [.. repositories];
            IQueryable<Guid> matchingMedia =
                from l in db.SourceFileHoldings
                join h in db.Holdings on l.HoldingId equals h.Id
                where wanted.Contains(h.RepositoryId)
                select l.MediaId;
            listing.Filters.Add((RepositoryFacet, r => matchingMedia.Contains(r.Id)));
        }

        if (query.NotRepositories is { Count: > 0 } notRepositories)
        {
            Guid[] excluded = [.. notRepositories];
            IQueryable<Guid> excludedMedia =
                from l in db.SourceFileHoldings
                join h in db.Holdings on l.HoldingId equals h.Id
                where excluded.Contains(h.RepositoryId)
                select l.MediaId;
            listing.Filters.Add((RepositoryFacet, r => !excludedMedia.Contains(r.Id)));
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

        return listing;
    }

    private IQueryable<Row> Rows() =>
        from m in db.Media.AsNoTracking()
        join s in db.Sources.AsNoTracking() on m.SourceId equals s.Id
        select new Row
        {
            Id = m.Id,
            SourceId = s.Id,
            SourceTitle = s.Title,
            Name = m.Name,
            OriginalFileName = m.OriginalFileName,
            SearchText = m.SearchText,
            ContentType = m.ContentType,
            TypeKey = m.ContentType == "image/jpeg" ? FileListQuery.TypeJpeg
                : m.ContentType == "image/png" ? FileListQuery.TypePng
                : m.ContentType == "image/webp" ? FileListQuery.TypeWebp
                : m.ContentType == "image/tiff" ? FileListQuery.TypeTiff
                : m.ContentType == "application/pdf" ? FileListQuery.TypePdf
                : m.ContentType == "application/zip" ? FileListQuery.TypeZip
                : FileListQuery.TypeOther,
            ByteSize = m.ByteSize,
            CreatedAt = m.CreatedAt,
        };

    private static IQueryable<Row> Ordered(IQueryable<Row> rows, FileListQuery query)
    {
        bool descending = query.Descending;
        IOrderedQueryable<Row> By<T>(Expression<Func<Row, T>> value, Expression<Func<Row, bool>>? missing = null) =>
            ListQuery.OrderBy(rows, descending, value, missing, r => r.CreatedAt, r => r.Id);

        return query.Sort switch
        {
            FileListQuery.ByUploaded => ListQuery.OrderByAdded(rows, descending, r => r.CreatedAt, r => r.Id),
            FileListQuery.ByName => By(r => r.Name, r => r.Name == null || r.Name == ""),
            FileListQuery.ByType => By(r => r.TypeKey),
            FileListQuery.BySize => By(r => r.ByteSize),
            _ => By(r => r.SourceTitle),
        };
    }

    private static async Task<Tally> TallyAsync(FacetedListing<Row> listing, FileListQuery query, CancellationToken ct)
    {
        List<Cell> cells = await listing.Matching(TypeFacet)
            .GroupBy(r => r.TypeKey)
            .Select(g => new Cell(g.Key, g.Count()))
            .ToListAsync(ct);

        IReadOnlyList<string> types = query.Types ?? [];
        Dictionary<string, int> byType = FileListQuery.FileTypes.ToDictionary(
            t => t,
            t => cells.FirstOrDefault(c => c.TypeKey == t)?.Count ?? 0);

        int total = types.Count == 0
            ? cells.Sum(c => c.Count)
            : cells.Where(c => types.Contains(c.TypeKey)).Sum(c => c.Count);

        return new Tally(total, new FileListFacets(byType));
    }

    private static Dictionary<string, int> ZeroTypeFacets() =>
        FileListQuery.FileTypes.ToDictionary(t => t, _ => 0);

    private sealed record Cell(string TypeKey, int Count);

    private sealed record Tally(int Total, FileListFacets Facets);

    private sealed class Row
    {
        public Guid Id { get; init; }

        public Guid SourceId { get; init; }

        public string SourceTitle { get; init; } = "";

        public string? Name { get; init; }

        public string? OriginalFileName { get; init; }

        public string SearchText { get; init; } = "";

        public string ContentType { get; init; } = "";

        public string TypeKey { get; init; } = "";

        public long ByteSize { get; init; }

        public DateTimeOffset CreatedAt { get; init; }
    }
}

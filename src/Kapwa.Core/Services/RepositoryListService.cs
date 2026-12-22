using System.Linq.Expressions;

using Kapwa.Core.Model;
using Kapwa.Core.Reads;

using Microsoft.EntityFrameworkCore;

namespace Kapwa.Core.Services;

// The repositories list: every live repository, searched by name, filtered, sorted and paged in Postgres.
public class RepositoryListService(KapwaDbContext db, ReadAudience audience)
{
    public async Task<RepositoryTableResult> ListAsync(Actor actor, RepositoryListQuery query, CancellationToken ct)
    {
        // Sets which sources are counted.
        await audience.ForAsync(actor, ct);
        IQueryable<Row> matching = Rows();
        if (query.Text is not null)
        {
            string normalized = ListRules.NormalizeQuery(query.Text);
            matching = matching.Where(r => r.SearchText.Contains(normalized));
        }

        if (query.HasSources is { } hasSources)
        {
            matching = matching.Where(r => hasSources ? r.SourceCount > 0 : r.SourceCount == 0);
        }

        if (query.HasLink is { } hasLink)
        {
            matching = matching.Where(r => hasLink ? r.Url != null && r.Url != "" : r.Url == null || r.Url == "");
        }

        int total = await matching.CountAsync(ct);
        long skip = (long)(query.Page - 1) * query.PageSize;
        List<Row> page = skip >= total
            ? []
            : await Ordered(matching, query).Skip((int)skip).Take(query.PageSize).ToListAsync(ct);

        List<RepositoryTableItem> items = [.. page.Select(r => new RepositoryTableItem(
            r.Id,
            r.SourceCount,
            r.CreatedAt,
            new UntrustedRepositoryTableText(r.Name, r.Url)))];

        return new RepositoryTableResult(items, total, query.Page, query.PageSize);
    }

    private IQueryable<Row> Rows()
    {
        var sourceCounts = db.Holdings.AsNoTracking()
            .Where(h => db.Sources.Any(s => s.Id == h.SourceId))
            .GroupBy(h => h.RepositoryId)
            .Select(g => new { RepositoryId = g.Key, Count = g.Select(h => h.SourceId).Distinct().Count() });

        return
            from repo in db.Repositories.AsNoTracking()
            join sc in sourceCounts on repo.Id equals sc.RepositoryId into sourcesFound
            from sc in sourcesFound.DefaultIfEmpty()
            select new Row
            {
                Id = repo.Id,
                Name = repo.Name,
                SearchText = repo.SearchText,
                Url = repo.Url,
                SourceCount = (int?)sc.Count ?? 0,
                CreatedAt = repo.CreatedAt,
            };
    }

    private static IQueryable<Row> Ordered(IQueryable<Row> rows, RepositoryListQuery query)
    {
        bool descending = query.Descending;
        IOrderedQueryable<Row> By<T>(Expression<Func<Row, T>> value, Expression<Func<Row, bool>>? missing = null) =>
            ListQuery.OrderBy(rows, descending, value, missing, r => r.CreatedAt, r => r.Id);

        return query.Sort switch
        {
            RepositoryListQuery.ByAdded => ListQuery.OrderByAdded(rows, descending, r => r.CreatedAt, r => r.Id),
            RepositoryListQuery.ByName => By(r => r.Name),
            _ => By(r => r.SourceCount),
        };
    }

    private sealed class Row
    {
        public Guid Id { get; init; }

        public string Name { get; init; } = "";

        public string SearchText { get; init; } = "";

        public string? Url { get; init; }

        public int SourceCount { get; init; }

        public DateTimeOffset CreatedAt { get; init; }
    }
}

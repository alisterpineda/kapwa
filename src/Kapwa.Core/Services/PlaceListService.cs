using System.Linq.Expressions;

using Kapwa.Core.Model;
using Kapwa.Core.Reads;

using Microsoft.EntityFrameworkCore;

namespace Kapwa.Core.Services;

// The places list: every live place, searched by main or alternative name, filtered, sorted and paged in Postgres.
// Fact and person counts exclude facts with a masked non-parent participant, and a place whose coordinates PlaceService
// withholds from the audience counts as having none.
public class PlaceListService(KapwaDbContext db, ReadAudience audience)
{
    private const string SearchFacet = "q";
    private const string ParentFacet = "parent";

    public async Task<PlaceTableResult> ListAsync(Actor actor, PlaceListQuery query, CancellationToken ct)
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
            return new PlaceTableResult([], total, query.Page, query.PageSize);
        }

        Dictionary<Guid, PageRow> shown = await Rows(listing.Rules, listing.LocatedIds, [.. pageIds])
            .Select(r => new PageRow
            {
                Id = r.Id,
                Name = r.Name,
                SearchText = r.SearchText,
                ParentPlaceId = r.ParentPlaceId,
                FactCount = r.FactCount,
                PersonCount = r.PersonCount,
                ChildCount = r.ChildCount,
                HasCoordinates = r.HasCoordinates,
                CreatedAt = r.CreatedAt,
            })
            .ToDictionaryAsync(r => r.Id, ct);

        List<PageRow> page = [.. pageIds.Select(id => shown[id])];
        Dictionary<Guid, IReadOnlyList<string>> above = await ReadQueries.NamesUpFromAsync(db, page.Select(r => r.ParentPlaceId), ct);

        Dictionary<Guid, string> writtenAs = [];
        if (listing.Search is { } normalized)
        {
            Guid[] altOnly = [.. page.Where(r => !r.SearchText.Contains(normalized, StringComparison.Ordinal)).Select(r => r.Id)];
            if (altOnly.Length > 0)
            {
                List<PlaceName> matches = await db.PlaceNames.AsNoTracking()
                    .Where(n => altOnly.Contains(n.PlaceId) && n.SearchText.Contains(normalized))
                    .OrderBy(n => n.Order)
                    .ThenBy(n => n.Id)
                    .ToListAsync(ct);
                writtenAs = matches.GroupBy(n => n.PlaceId).ToDictionary(g => g.Key, g => g.First().Name);
            }
        }

        List<PlaceTableItem> items = [.. page.Select(r => new PlaceTableItem(
            r.Id,
            r.ParentPlaceId,
            r.FactCount,
            r.PersonCount,
            r.ChildCount,
            r.HasCoordinates,
            r.CreatedAt,
            new UntrustedPlaceTableText(
                r.Name,
                r.ParentPlaceId is { } parentId && above.TryGetValue(parentId, out IReadOnlyList<string>? path) && path.Count > 0
                    ? string.Join(", ", path)
                    : null,
                writtenAs.GetValueOrDefault(r.Id))))];

        return new PlaceTableResult(items, total, query.Page, query.PageSize);
    }

    // The parent places a parent filter can pick from under every other filter, narrowed by find, most common first.
    public async Task<ListOptionsResult> ParentsAsync(Actor actor, PlaceListQuery query, string? find, CancellationToken ct)
    {
        Listing listing = await ListingAsync(actor, query, ct);
        string? normalized = find is null ? null : TextNormalizer.Normalize(find);
        var options = await (
            from r in listing.Matching(ParentFacet)
            where r.ParentPlaceId != null
            join parent in db.Places.AsNoTracking() on r.ParentPlaceId equals parent.Id
            where normalized == null
                || parent.SearchText.Contains(normalized)
                || db.PlaceNames.Any(n => n.PlaceId == parent.Id && n.SearchText.Contains(normalized))
            select new { parent.Id, parent.Name })
            .GroupBy(x => new { x.Id, x.Name })
            .Select(g => new { g.Key.Id, g.Key.Name, Count = g.Count() })
            .OrderByDescending(o => o.Count)
            .ThenBy(o => o.Name)
            .ThenBy(o => o.Id)
            .Take(ListQuery.OptionLimit)
            .ToListAsync(ct);

        return new ListOptionsResult([.. options.Select(o => new ListOption(o.Id, o.Count, new UntrustedListOption(o.Name)))]);
    }

    private async Task<Listing> ListingAsync(Actor actor, PlaceListQuery query, CancellationToken ct)
    {
        AudienceRules rules = await audience.ForAsync(actor, ct);
        Guid[]? locatedIds = await ReadQueries.LocatedPlaceIdsAsync(db, rules, db.Facts.AsNoTracking(), ct);
        Listing listing = new(Rows(rules, locatedIds), rules, locatedIds);

        if (query.Text is not null)
        {
            string normalized = ListRules.NormalizeQuery(query.Text);
            listing.Search = normalized;
            listing.Filters.Add((SearchFacet, r =>
                r.SearchText.Contains(normalized)
                || db.PlaceNames.Any(n => n.PlaceId == r.Id && n.SearchText.Contains(normalized))));
        }

        if (query.Parents is { Count: > 0 } parents)
        {
            Guid[] wanted = [.. parents];
            listing.Filters.Add((ParentFacet, r => r.ParentPlaceId != null && wanted.Contains(r.ParentPlaceId.Value)));
        }

        if (query.NotParents is { Count: > 0 } notParents)
        {
            Guid[] excluded = [.. notParents];
            listing.Filters.Add((ParentFacet, r => r.ParentPlaceId == null || !excluded.Contains(r.ParentPlaceId.Value)));
        }

        if (query.HasFacts is { } hasFacts)
        {
            listing.Filters.Add(("facts", r => hasFacts ? r.FactCount > 0 : r.FactCount == 0));
        }

        if (query.HasChildren is { } hasChildren)
        {
            listing.Filters.Add(("children", r => hasChildren ? r.ChildCount > 0 : r.ChildCount == 0));
        }

        if (query.HasCoordinates is { } hasCoordinates)
        {
            listing.Filters.Add(("coordinates", r => r.HasCoordinates == hasCoordinates));
        }

        return listing;
    }

    // LocatedIds are the places whose coordinates the audience is given, or null when it is given them all.
    private IQueryable<Row> Rows(AudienceRules rules, Guid[]? locatedIds, Guid[]? only = null)
    {
        Guid[] maskedIds = [.. rules.LivingIds];
        bool locatesAll = locatedIds is null;
        Guid[] located = locatedIds ?? [];
        IQueryable<Place> places = db.Places.AsNoTracking();
        IQueryable<Fact> visibleFacts = ReadQueries.VisiblePlaceFacts(db, db.Facts.AsNoTracking().Where(f => f.PlaceId != null), maskedIds);
        IQueryable<Place> children = db.Places.AsNoTracking().Where(p => p.ParentPlaceId != null);

        if (only is not null)
        {
            places = places.Where(p => only.Contains(p.Id));
            visibleFacts = visibleFacts.Where(f => only.Contains(f.PlaceId!.Value));
            children = children.Where(p => only.Contains(p.ParentPlaceId!.Value));
        }

        var factCounts = visibleFacts
            .GroupBy(f => f.PlaceId!.Value)
            .Select(g => new { PlaceId = g.Key, Count = g.Count() });

        IQueryable<ReadQueries.PlacePersonCount> personCounts = ReadQueries.PlacePersonCounts(db, visibleFacts);

        var childCounts = children
            .GroupBy(p => p.ParentPlaceId!.Value)
            .Select(g => new { PlaceId = g.Key, Count = g.Count() });

        return
            from p in places
            join parent in db.Places.AsNoTracking() on p.ParentPlaceId equals parent.Id into parentFound
            from parent in parentFound.DefaultIfEmpty()
            join fc in factCounts on p.Id equals fc.PlaceId into factsFound
            from fc in factsFound.DefaultIfEmpty()
            join pc in personCounts on p.Id equals pc.PlaceId into peopleFound
            from pc in peopleFound.DefaultIfEmpty()
            join cc in childCounts on p.Id equals cc.PlaceId into childrenFound
            from cc in childrenFound.DefaultIfEmpty()
            select new Row
            {
                Id = p.Id,
                Name = p.Name,
                SearchText = p.SearchText,
                ParentPlaceId = p.ParentPlaceId,
                ParentName = parent != null ? parent.Name : null,
                FactCount = (int?)fc.Count ?? 0,
                PersonCount = (int?)pc.Count ?? 0,
                ChildCount = (int?)cc.Count ?? 0,
                HasCoordinates = p.Latitude != null && (locatesAll || located.Contains(p.Id)),
                CreatedAt = p.CreatedAt,
            };
    }

    private static IQueryable<Row> Ordered(IQueryable<Row> rows, PlaceListQuery query)
    {
        bool descending = query.Descending;
        IOrderedQueryable<Row> By<T>(Expression<Func<Row, T>> value, Expression<Func<Row, bool>>? missing = null) =>
            ListQuery.OrderBy(rows, descending, value, missing, r => r.CreatedAt, r => r.Id);

        return query.Sort switch
        {
            PlaceListQuery.ByAdded => ListQuery.OrderByAdded(rows, descending, r => r.CreatedAt, r => r.Id),
            PlaceListQuery.ByName => By(r => r.Name),
            PlaceListQuery.ByParent => By(r => r.ParentName, r => r.ParentName == null),
            PlaceListQuery.ByFacts => By(r => r.FactCount),
            PlaceListQuery.ByPeople => By(r => r.PersonCount),
            _ => By(r => r.ChildCount),
        };
    }

    private sealed class Listing(IQueryable<Row> rows, AudienceRules rules, Guid[]? locatedIds)
    {
        private readonly FacetedListing<Row> inner = new(rows);

        public AudienceRules Rules { get; } = rules;

        public Guid[]? LocatedIds { get; } = locatedIds;

        public string? Search { get; set; }

        public List<(string Facet, Expression<Func<Row, bool>> Keeps)> Filters => inner.Filters;

        public IQueryable<Row> Matching(params string[] leftOut) => inner.Matching(leftOut);
    }

    private sealed class Row
    {
        public Guid Id { get; init; }

        public string Name { get; init; } = "";

        public string SearchText { get; init; } = "";

        public Guid? ParentPlaceId { get; init; }

        public string? ParentName { get; init; }

        public int FactCount { get; init; }

        public int PersonCount { get; init; }

        public int ChildCount { get; init; }

        public bool HasCoordinates { get; init; }

        public DateTimeOffset CreatedAt { get; init; }
    }

    private sealed class PageRow
    {
        public Guid Id { get; init; }

        public string Name { get; init; } = "";

        public string SearchText { get; init; } = "";

        public Guid? ParentPlaceId { get; init; }

        public int FactCount { get; init; }

        public int PersonCount { get; init; }

        public int ChildCount { get; init; }

        public bool HasCoordinates { get; init; }

        public DateTimeOffset CreatedAt { get; init; }
    }
}

using Kapwa.Core.Model;
using Kapwa.Core.Reads;

using Microsoft.EntityFrameworkCore;

namespace Kapwa.Core.Services;

// The facts listed on a place's page, filtered, ordered by date and paged in Postgres. Like the place's counts, the list
// leaves out facts with a masked non-parent participant.
public class PlaceFactsService(KapwaDbContext db, IReadProjection projection, ReadAudience audience)
{
    // Null when there is no such live place.
    public async Task<PlaceFactsResult?> ListAsync(Actor actor, Guid placeId, PlaceFactsQuery query, CancellationToken ct)
    {
        if (!await db.Places.AnyAsync(p => p.Id == placeId, ct))
        {
            return null;
        }

        AudienceRules rules = await audience.ForAsync(actor, ct);
        IQueryable<Fact> listed = query.Within ? ReadQueries.FactsWithin(db, placeId) : db.Facts.AsNoTracking().Where(f => f.PlaceId == placeId);
        IQueryable<Fact> facts = ReadQueries.VisiblePlaceFacts(db, listed, [.. rules.LivingIds]);

        var byType = await facts
            .GroupBy(f => f.Type)
            .Select(g => new { Type = g.Key, Count = g.Count(), Earliest = g.Min(f => f.SortDate) })
            .ToListAsync(ct);
        List<PlaceFactTypeCount> types = byType
            .OrderBy(t => t.Earliest == null)
            .ThenBy(t => t.Earliest)
            .ThenBy(t => t.Type, StringComparer.Ordinal)
            .Select(t => new PlaceFactTypeCount(t.Type, t.Count))
            .ToList();
        int total = types.Where(t => query.Type is null || t.Type == query.Type).Sum(t => t.Count);

        long skip = (long)(query.Page - 1) * query.PageSize;
        List<Fact> page = [];
        if (skip < total)
        {
            IQueryable<Fact> kept = query.Type is null ? facts : facts.Where(f => f.Type == query.Type);
            page = await ReadQueries.InPlaceOrder(kept, query.Descending)
                .Skip((int)skip)
                .Take(query.PageSize)
                .ToListAsync(ct);
        }

        IReadOnlyList<FactView> views = await ReadQueries.FactViewsAsync(db, page, ct);
        Guid[] placesBelow = [.. page.Select(f => f.PlaceId!.Value).Where(id => id != placeId).Distinct()];
        Dictionary<Guid, IReadOnlyList<string>> paths = await ReadQueries.PathsWithinAsync(db, placesBelow, placeId, ct);
        List<PlaceWithinView> places = [.. placesBelow.Select(id => new PlaceWithinView(id, new UntrustedPlaceWithin(paths[id])))];
        return projection.Project(rules, new PlaceFactsResult(views, total, query.Page, query.PageSize, types, places));
    }
}

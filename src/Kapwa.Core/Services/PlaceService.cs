using Kapwa.Core.Batches;
using Kapwa.Core.Model;
using Kapwa.Core.Reads;

using Microsoft.EntityFrameworkCore;

namespace Kapwa.Core.Services;

public class PlaceService(BatchExecutor executor, KapwaDbContext db, IReadProjection projection)
{
    private const string PlaceRef = "place";

    public async Task<PlacePageView?> GetAsync(Actor actor, Guid placeId, CancellationToken ct)
    {
        Place? place = await db.Places.AsNoTracking().FirstOrDefaultAsync(p => p.Id == placeId, ct);
        if (place is null)
        {
            return null;
        }

        List<PlaceView> ancestors = (await ReadQueries.PlacesUpFromAsync(db, place.ParentPlaceId, ct)).Select(ReadQueries.ViewPlace).ToList();
        List<Place> childPlaces = await db.Places.AsNoTracking()
            .Where(p => p.ParentPlaceId == placeId)
            .OrderBy(p => p.Name)
            .ThenBy(p => p.Id)
            .ToListAsync(ct);
        Guid[] childIds = childPlaces.Select(p => p.Id).ToArray();
        Dictionary<Guid, int> childFactCounts = await db.Facts.AsNoTracking()
            .Where(f => f.PlaceId != null && childIds.Contains(f.PlaceId.Value))
            .GroupBy(f => f.PlaceId!.Value)
            .Select(g => new { PlaceId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(g => g.PlaceId, g => g.Count, ct);
        Dictionary<Guid, int> personCounts = await PersonCountsAsync([placeId, .. childIds], ct);
        List<PlaceChildView> children = childPlaces
            .Select(p => new PlaceChildView(p.Id, p.ParentPlaceId, new UntrustedPlaceName(p.Name), childFactCounts.GetValueOrDefault(p.Id), personCounts.GetValueOrDefault(p.Id)))
            .ToList();

        List<Fact> facts = await db.Facts.AsNoTracking()
            .Where(f => f.PlaceId == placeId)
            .OrderBy(f => f.SortDate == null)
            .ThenBy(f => f.SortDate)
            .ThenBy(f => f.Type)
            .ThenBy(f => f.Order)
            .ThenBy(f => f.Id)
            .ToListAsync(ct);
        IReadOnlyList<FactView> factViews = await ReadQueries.FactViewsAsync(db, facts, ct);
        int citationCount = factViews.SelectMany(f => f.Citations).Select(c => c.CitationId).Distinct().Count();

        return projection.Project(actor, new PlacePageView(place.Id, place.Version, new UntrustedPlaceName(place.Name), ancestors, children, facts.Count, factViews, personCounts.GetValueOrDefault(placeId), citationCount));
    }

    // How many people the facts at each place name in a role other than parent; a place with none has no item.
    private async Task<Dictionary<Guid, int>> PersonCountsAsync(Guid[] placeIds, CancellationToken ct) =>
        await db.FactParticipants.AsNoTracking()
            .Where(p => p.Role != Vocabulary.Parent)
            .Join(db.Facts.Where(f => f.PlaceId != null && placeIds.Contains(f.PlaceId.Value)), p => p.FactId, f => f.Id, (p, f) => new { PlaceId = f.PlaceId!.Value, p.PersonId })
            .GroupBy(x => x.PlaceId)
            .Select(g => new { PlaceId = g.Key, Count = g.Select(x => x.PersonId).Distinct().Count() })
            .ToDictionaryAsync(g => g.PlaceId, g => g.Count, ct);

    public async Task<Guid> CreateAsync(Actor actor, string name, Guid? parentPlaceId, CancellationToken ct)
    {
        BatchExecutor.RequireWrite(actor);
        BatchResult batch = await executor.ExecuteAsync(actor, new BatchRequest([new CreatePlaceOperation(PlaceRef, name, ParentOf(parentPlaceId))], null), ct);
        return batch.Results.First(r => r.Ref == PlaceRef).RecordId;
    }

    public async Task UpdateAsync(Actor actor, Guid placeId, string name, Guid? parentPlaceId, CancellationToken ct)
    {
        BatchExecutor.RequireWrite(actor);
        await executor.ExecuteAsync(actor, new BatchRequest([new UpdatePlaceOperation(null, new RecordRef(placeId, null), name, ParentOf(parentPlaceId))], null), ct);
    }

    private static RecordRef? ParentOf(Guid? parentPlaceId) => parentPlaceId is { } id ? new RecordRef(id, null) : null;
}
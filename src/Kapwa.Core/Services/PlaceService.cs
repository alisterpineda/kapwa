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
        List<PlaceView> children = (await db.Places.AsNoTracking()
            .Where(p => p.ParentPlaceId == placeId)
            .OrderBy(p => p.Name)
            .ThenBy(p => p.Id)
            .ToListAsync(ct))
            .Select(ReadQueries.ViewPlace)
            .ToList();
        int factCount = await db.Facts.AsNoTracking().CountAsync(f => f.PlaceId == placeId, ct);

        return projection.Project(actor, new PlacePageView(place.Id, place.Version, new UntrustedPlaceName(place.Name), ancestors, children, factCount));
    }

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

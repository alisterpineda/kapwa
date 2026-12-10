using Kapwa.Core.Batches;
using Kapwa.Core.Model;
using Kapwa.Core.Reads;

using Microsoft.EntityFrameworkCore;

namespace Kapwa.Core.Services;

public class PlaceService(BatchExecutor executor, KapwaDbContext db, IReadProjection projection)
{
    private const string PlaceRef = "place";

    // The most names a typed path or a chain of new places can have, and the most places a path's top name is tried at.
    private const int MaxPathLength = 12;
    private const int MaxPathMatches = 20;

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
        BatchResult batch = await executor.ExecuteAsync(actor, new BatchRequest([new CreatePlaceOperation(PlaceRef, name, ParentOf(parentPlaceId))], null), ct);
        return batch.Results.First(r => r.Ref == PlaceRef).RecordId;
    }

    public async Task UpdateAsync(Actor actor, Guid placeId, string name, Guid? parentPlaceId, CancellationToken ct)
    {
        await executor.ExecuteAsync(actor, new BatchRequest([new UpdatePlaceOperation(null, new RecordRef(placeId, null), name, ParentOf(parentPlaceId))], null), ct);
    }

    // Reads a typed path, most specific name first and separated by commas, against the tree. The top name may be any
    // place of that name, so a path can leave out the levels above it, and each name below it must be a child of the
    // one before. Only the readings that get furthest down the path are given; a path whose top name no place has is
    // read as all new.
    public async Task<PlacePathMatches> MatchPathAsync(Actor actor, string path, CancellationToken ct)
    {
        string[] topDown = SplitPath(path).Reverse().ToArray();
        string[] normalized = topDown.Select(TextNormalizer.Normalize).ToArray();

        List<Place> tops = await db.Places.AsNoTracking()
            .Where(p => p.SearchText == normalized[0])
            .OrderBy(p => p.CreatedAt)
            .ThenBy(p => p.Id)
            .Take(MaxPathMatches)
            .ToListAsync(ct);
        List<(Place Place, int Depth)> reached = [];
        foreach (Place top in tops)
        {
            Place deepest = top;
            int depth = 1;
            while (depth < normalized.Length
                && await db.Places.AsNoTracking()
                    .Where(p => p.ParentPlaceId == deepest.Id && p.SearchText == normalized[depth])
                    .OrderBy(p => p.CreatedAt)
                    .ThenBy(p => p.Id)
                    .FirstOrDefaultAsync(ct) is { } child)
            {
                deepest = child;
                depth++;
            }

            reached.Add((deepest, depth));
        }

        if (reached.Count == 0)
        {
            return projection.Project(actor, new PlacePathMatches([new PlacePathMatch(null, new UntrustedPlacePath([], topDown))]));
        }

        int furthest = reached.Max(r => r.Depth);
        List<(Place Place, int Depth)> best = reached.Where(r => r.Depth == furthest).ToList();
        Dictionary<Guid, IReadOnlyList<string>> above = await ReadQueries.NamesUpFromAsync(db, best.Select(r => (Guid?)r.Place.Id), ct);
        List<PlacePathMatch> matches = best
            .Select(r => new PlacePathMatch(r.Place.Id, new UntrustedPlacePath(above[r.Place.Id], topDown[r.Depth..])))
            .ToList();
        return projection.Project(actor, new PlacePathMatches(matches));
    }

    // Creates a chain of places in one batch, each inside the one before and the first inside the parent given, or at
    // the top. Answers the last one's ID.
    public async Task<Guid> CreatePathAsync(Actor actor, Guid? parentPlaceId, IReadOnlyList<string> names, CancellationToken ct)
    {
        if (names.Count is 0 or > MaxPathLength)
        {
            throw new BatchRejectedException("invalid_value", $"A path needs from 1 to {MaxPathLength} place names.");
        }

        List<BatchOperation> operations = [];
        RecordRef? parent = ParentOf(parentPlaceId);
        for (int i = 0; i < names.Count; i++)
        {
            string reference = $"{PlaceRef}{i}";
            operations.Add(new CreatePlaceOperation(reference, (names[i] ?? "").Trim(), parent));
            parent = new RecordRef(null, reference);
        }

        BatchResult batch = await executor.ExecuteAsync(actor, new BatchRequest(operations, null), ct);
        return batch.Results.First(r => r.Ref == $"{PlaceRef}{names.Count - 1}").RecordId;
    }

    // The names of a typed path, most specific first, with blank ones dropped.
    private static string[] SplitPath(string path)
    {
        string[] parts = path.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length is 0 or > MaxPathLength)
        {
            throw new BatchRejectedException("invalid_value", $"A path needs from 1 to {MaxPathLength} place names, separated by commas.");
        }

        if (parts.Any(p => p.Length > TextLimits.Short))
        {
            throw new BatchRejectedException("invalid_value", $"A place name can be at most {TextLimits.Short} characters.");
        }

        return parts;
    }

    private static RecordRef? ParentOf(Guid? parentPlaceId) => parentPlaceId is { } id ? new RecordRef(id, null) : null;
}
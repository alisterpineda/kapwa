using Kapwa.Core.Dates;
using Kapwa.Core.Model;
using Kapwa.Core.Reads;

using Microsoft.EntityFrameworkCore;

namespace Kapwa.Core.Services;

// The places of the tree as a map draws them. Like a place's counts, the map leaves out facts with a masked non-parent
// participant, and it draws only places with a fact left at them or inside them, so it gives no coordinates that
// ReadQueries.LocatedPlaceIdsAsync withholds.
public class PlaceMapService(KapwaDbContext db, ReadAudience audience)
{
    // How many of the places without coordinates inside a pin's place the pin names.
    private const int NamedPlaces = 5;

    public async Task<PlaceMapResult> GetAsync(Actor actor, PlaceMapQuery query, CancellationToken ct)
    {
        AudienceRules rules = await audience.ForAsync(actor, ct);
        IQueryable<Fact> visible = ReadQueries.VisiblePlaceFacts(db, db.Facts.AsNoTracking().Where(f => f.PlaceId != null), [.. rules.LivingIds]);
        List<string> types = await visible.Select(f => f.Type).Distinct().ToListAsync(ct);
        Dictionary<Guid, int> factCounts = await FactCountsAsync(visible, query, ct);

        List<MapPlace> places = await db.Places.AsNoTracking()
            .OrderBy(p => p.Name)
            .ThenBy(p => p.Id)
            .Select(p => new MapPlace(p.Id, p.Name, p.ParentPlaceId, p.Latitude, p.Longitude))
            .ToListAsync(ct);
        Dictionary<Guid, MapPlace> byId = places.ToDictionary(p => p.Id);
        IEnumerable<MapPlace> UpFrom(Guid? placeId) => ReadQueries.PlacesUpFrom(placeId, byId, p => p.ParentPlaceId);

        // The places with facts to show, in order of name, by the place each is drawn at: itself, else the nearest above
        // with coordinates, else none.
        ILookup<Guid?, MapPlace> drawnAt = places
            .Where(p => factCounts.ContainsKey(p.Id))
            .ToLookup(p => UpFrom(p.Id).FirstOrDefault(above => above.Latitude is not null)?.Id);

        List<PlaceMapPin> pins = [];
        foreach (MapPlace place in places)
        {
            if (place is not { Latitude: { } latitude, Longitude: { } longitude })
            {
                continue;
            }

            int direct = factCounts.GetValueOrDefault(place.Id);
            List<MapPlace> rolledUp = query.IncludeRolledUp ? [.. drawnAt[place.Id].Where(p => p.Id != place.Id)] : [];
            if (direct == 0 && rolledUp.Count == 0)
            {
                continue;
            }

            List<string> parents = [.. UpFrom(place.ParentPlaceId).Select(p => p.Name)];
            pins.Add(new PlaceMapPin(
                place.Id,
                latitude,
                longitude,
                parents.Count,
                direct,
                rolledUp.Sum(p => factCounts[p.Id]),
                rolledUp.Count,
                [.. rolledUp
                    .OrderByDescending(p => factCounts[p.Id])
                    .Take(NamedPlaces)
                    .Select(p => new RolledUpPlaceView(p.Id, factCounts[p.Id], new UntrustedPlaceName(p.Name)))],
                new UntrustedPlaceMapText(place.Name, parents.Count > 0 ? string.Join(", ", parents) : null)));
        }

        return new PlaceMapResult(pins, drawnAt[null].Count(), [.. Vocabulary.FactTypes.Where(types.Contains)]);
    }

    // How many of the facts the query keeps are at each place; a place with none has no item.
    private async Task<Dictionary<Guid, int>> FactCountsAsync(IQueryable<Fact> facts, PlaceMapQuery query, CancellationToken ct)
    {
        if (query.Types.Count > 0)
        {
            string[] types = [.. query.Types];
            facts = facts.Where(f => types.Contains(f.Type));
        }

        if (query.YearFrom is null && query.YearTo is null)
        {
            return await facts
                .GroupBy(f => f.PlaceId!.Value)
                .Select(g => new { PlaceId = g.Key, Count = g.Count() })
                .ToDictionaryAsync(g => g.PlaceId, g => g.Count, ct);
        }

        // A state with no date of its own holds as of the dates of the records it cites.
        string[] states = [.. Vocabulary.StateFactTypes];
        IQueryable<Fact> undatedStates = facts.Where(f => f.Date == null && states.Contains(f.Type));
        var records = await (
            from l in db.CitationLinks.AsNoTracking()
            join f in undatedStates on l.FactId equals f.Id
            join r in ReadQueries.RecordDates(db) on l.CitationId equals r.CitationId
            select new { FactId = f.Id, r.Date })
            .ToListAsync(ct);
        HashSet<Guid> byRecord = [.. records.Where(r => InYears(r.Date, query)).Select(r => r.FactId)];

        var dated = await facts.Select(f => new { f.Id, PlaceId = f.PlaceId!.Value, f.Date }).ToListAsync(ct);
        return dated
            .Where(f => InYears(f.Date, query) || byRecord.Contains(f.Id))
            .GroupBy(f => f.PlaceId)
            .ToDictionary(g => g.Key, g => g.Count());
    }

    // Whether any day the date can mean is in the years asked for.
    private static bool InYears(string? date, PlaceMapQuery query) =>
        date is not null
        && DateParser.TryParseSpan(date, out DateSpan span)
        && !(span.Earliest?.Year > query.YearTo)
        && !(span.Latest?.Year < query.YearFrom);

    private sealed record MapPlace(Guid Id, string Name, Guid? ParentPlaceId, decimal? Latitude, decimal? Longitude);
}

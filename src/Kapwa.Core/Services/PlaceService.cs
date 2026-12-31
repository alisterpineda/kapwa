using Kapwa.Core.Model;
using Kapwa.Core.Reads;
using Kapwa.Core.Writes;

using Microsoft.EntityFrameworkCore;

namespace Kapwa.Core.Services;

public class PlaceService(TreeWriter writer, TreeWrites writes, KapwaDbContext db, IReadProjection projection, ReadAudience audience)
{
    // The most names a typed path or a chain of new places can have, and the most places a path's top name is tried at.
    public const int MaxPathLength = 12;
    private const int MaxPathMatches = 20;

    // The place with every fact at exactly it. Null when there is no such live place.
    public async Task<PlaceWithFactsView?> GetAsync(Actor actor, Guid placeId, CancellationToken ct)
    {
        if (await ReadAsync(actor, placeId, ct) is not { } read)
        {
            return null;
        }

        List<Fact> facts = await ReadQueries.InPlaceOrder(db.Facts.AsNoTracking().Where(f => f.PlaceId == placeId), descending: false).ToListAsync(ct);
        IReadOnlyList<FactView> factViews = await ReadQueries.FactViewsAsync(db, facts, ct);

        return projection.Project(read.Rules, new PlaceWithFactsView(read.Place.Id, read.Place.Version, read.Text, read.Latitude, read.Longitude, read.Ancestors, read.Children, read.Totals.FactCount, factViews, read.Totals.PersonCount, read.Totals.CitationCount));
    }

    // The place as its page reads it, without its facts and with the totals that include the places inside it. Null when
    // there is no such live place.
    public async Task<PlacePageView?> GetPageAsync(Actor actor, Guid placeId, CancellationToken ct)
    {
        if (await ReadAsync(actor, placeId, ct) is not { } read)
        {
            return null;
        }

        PlaceTotals withPlacesWithin = await CountAsync(VisibleFacts(ReadQueries.FactsWithin(db, placeId), read.MaskedIds), ct);

        return projection.Project(read.Rules, new PlacePageView(read.Place.Id, read.Place.Version, read.Text, read.Latitude, read.Longitude, read.Ancestors, read.Children, read.Totals.FactCount, read.Totals.PersonCount, read.Totals.CitationCount, withPlacesWithin));
    }

    // What both reads of a place share: its names, the places above and directly inside it, and the counts at exactly it.
    private async Task<PlaceRead?> ReadAsync(Actor actor, Guid placeId, CancellationToken ct)
    {
        Place? place = await db.Places.AsNoTracking().FirstOrDefaultAsync(p => p.Id == placeId, ct);
        if (place is null)
        {
            return null;
        }

        AudienceRules rules = await audience.ForAsync(actor, ct);
        Guid[] maskedIds = [.. rules.LivingIds];
        List<string> alternativeNames = await db.PlaceNames.AsNoTracking()
            .Where(n => n.PlaceId == placeId)
            .OrderBy(n => n.Order)
            .ThenBy(n => n.Id)
            .Select(n => n.Name)
            .ToListAsync(ct);
        List<PlaceView> ancestors = (await ReadQueries.PlacesUpFromAsync(db, place.ParentPlaceId, ct)).Select(ReadQueries.ViewPlace).ToList();
        List<Place> childPlaces = await db.Places.AsNoTracking()
            .Where(p => p.ParentPlaceId == placeId)
            .OrderBy(p => p.Name)
            .ThenBy(p => p.Id)
            .ToListAsync(ct);
        var withinChildren = VisibleFacts(db.Facts.AsNoTracking(), maskedIds)
            .Join(PlaceBranches.Below(db, placeId), f => f.PlaceId, b => (Guid?)b.PlaceId, (f, b) => new { f.Id, b.ChildId });
        Dictionary<Guid, int> childFactCounts = await withinChildren
            .GroupBy(f => f.ChildId)
            .Select(g => new { ChildId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(g => g.ChildId, g => g.Count, ct);
        Dictionary<Guid, int> childPersonCounts = await db.FactParticipants.AsNoTracking()
            .Where(p => p.Role != Vocabulary.Parent)
            .Join(withinChildren, p => p.FactId, f => f.Id, (p, f) => new { f.ChildId, p.PersonId })
            .GroupBy(x => x.ChildId)
            .Select(g => new { ChildId = g.Key, Count = g.Select(x => x.PersonId).Distinct().Count() })
            .ToDictionaryAsync(g => g.ChildId, g => g.Count, ct);
        PlaceTotals totals = await CountAsync(VisibleFacts(db.Facts.AsNoTracking().Where(f => f.PlaceId == placeId), maskedIds), ct);

        Guid[]? locatedIds = await ReadQueries.LocatedPlaceIdsAsync(db, rules, ReadQueries.FactsWithin(db, placeId), ct);
        bool Located(Guid id) => locatedIds?.Contains(id) ?? true;
        List<PlaceChildView> children = childPlaces
            .Select(p =>
            {
                bool located = Located(p.Id);
                return new PlaceChildView(
                    p.Id, p.ParentPlaceId, new UntrustedPlaceName(p.Name), located ? p.Latitude : null, located ? p.Longitude : null, childFactCounts.GetValueOrDefault(p.Id), childPersonCounts.GetValueOrDefault(p.Id));
            })
            .ToList();
        bool placeLocated = Located(placeId);

        return new PlaceRead(
            place, rules, maskedIds, new UntrustedPlaceText(place.Name, alternativeNames, place.Notes), placeLocated ? place.Latitude : null, placeLocated ? place.Longitude : null, ancestors, children, totals);
    }

    // The live place a merged place's ID now leads to, or null when the ID is of no merged place.
    public Task<Guid?> MergedIntoAsync(Guid placeId, CancellationToken ct) => ReadQueries.MergedPlaceAsync(db, placeId, ct);

    private IQueryable<Fact> VisibleFacts(IQueryable<Fact> facts, Guid[] maskedIds) =>
        ReadQueries.VisiblePlaceFacts(db, facts, maskedIds);

    // The counts over the facts given, which must be the visible ones. Only the citations the reader can see are counted.
    private async Task<PlaceTotals> CountAsync(IQueryable<Fact> visibleFacts, CancellationToken ct)
    {
        int factCount = await visibleFacts.CountAsync(ct);
        int personCount = await db.FactParticipants.AsNoTracking()
            .Where(p => p.Role != Vocabulary.Parent && visibleFacts.Any(f => f.Id == p.FactId))
            .Select(p => p.PersonId)
            .Distinct()
            .CountAsync(ct);
        int citationCount = await ReadQueries.ShownCitationLinks(db)
            .Where(l => visibleFacts.Any(f => (Guid?)f.Id == l.FactId))
            .Select(l => l.CitationId)
            .Distinct()
            .CountAsync(ct);
        return new PlaceTotals(factCount, personCount, citationCount);
    }

    private sealed record PlaceRead(
        Place Place,
        AudienceRules Rules,
        Guid[] MaskedIds,
        UntrustedPlaceText Text,
        decimal? Latitude,
        decimal? Longitude,
        IReadOnlyList<PlaceView> Ancestors,
        IReadOnlyList<PlaceChildView> Children,
        PlaceTotals Totals);

    // Writes one place, inside its parent or at the top, with its other names, notes and coordinates.
    public async Task<CreatePlaceResult> CreateAsync(Actor actor, NewPlace place, CancellationToken ct)
    {
        if (place is null)
        {
            throw new WriteRejectedException("invalid_value", "A place is required.");
        }

        (Guid? batchId, Guid placeId) = await writer.RunAsync(
            actor, ct => AddNewPlaceAsync(writes, place.Name, place.ParentPlaceId, place.AlternativeNames, place.Notes, ct, place.Latitude, place.Longitude), ct);
        return new CreatePlaceResult(batchId ?? throw new InvalidOperationException("The write saved nothing."), placeId);
    }

    // Changes the place's notes and coordinates when the patch gives them, empties those that Clear lists and keeps its names and
    // parent. Coordinates are given and emptied as a pair.
    public async Task<UpdateResult> PatchAsync(Actor actor, Guid placeId, PlacePatch patch, CancellationToken ct)
    {
        HashSet<string> clear = PatchValues.Cleared(patch.Clear, ["notes", "coordinates"]);
        bool movesPin = patch.Latitude is not null || patch.Longitude is not null;
        bool clearsPin = PatchValues.Cleared("coordinates", movesPin, clear);
        Guid? batchId = await writer.RunAsync(
            actor,
            async ct =>
            {
                Place? stored = await db.Places.AsNoTracking().SingleOrDefaultAsync(p => p.Id == placeId, ct);
                if (stored is null)
                {
                    throw await ReadQueries.MergedPlaceAsync(db, placeId, ct) is { } keptId
                        ? TreeWrites.PlaceMerged(placeId, keptId)
                        : new WriteRejectedException("record_not_found", "The place does not exist.");
                }

                (decimal? latitude, decimal? longitude) = movesPin || clearsPin ? (patch.Latitude, patch.Longitude) : (stored.Latitude, stored.Longitude);
                await writes.UpdatePlaceAsync(
                    placeId, stored.Name, stored.ParentPlaceId, PatchValues.Overlay("notes", patch.Notes, stored.Notes, clear), latitude, longitude, ct);
            },
            ct);
        return new UpdateResult(batchId, placeId);
    }

    // Writes a place, then its other names in the order listed, and answers the place's ID.
    internal static async Task<Guid> AddNewPlaceAsync(
        TreeWrites writes, string name, Guid? parentPlaceId, IReadOnlyList<string>? alternativeNames, string? notes, CancellationToken ct, decimal? latitude = null, decimal? longitude = null)
    {
        List<string> others = ListedNames(alternativeNames);
        Guid placeId = await writes.CreatePlaceAsync(name, parentPlaceId, notes, latitude, longitude, ct);
        for (int i = 0; i < others.Count; i++)
        {
            await writes.CreatePlaceNameAsync(placeId, others[i], i, ct);
        }

        return placeId;
    }

    // Deletes a place nothing is in, with its other names: they go first so the check that nothing uses the place passes.
    public async Task DeleteAsync(Actor actor, Guid placeId, CancellationToken ct)
    {
        await writer.RunAsync(
            actor,
            async ct =>
            {
                List<Guid> nameIds = await db.PlaceNames.AsNoTracking().Where(n => n.PlaceId == placeId).OrderBy(n => n.Order).ThenBy(n => n.Id).Select(n => n.Id).ToListAsync(ct);
                foreach (Guid nameId in nameIds)
                {
                    await writes.DeleteAsync(RecordTypes.PlaceName, nameId, ct);
                }

                await writes.DeleteAsync(RecordTypes.Place, placeId, ct);
            },
            ct);
    }

    // Merges a place into another in one batch: its facts, child places and names move to the one that stays, its main
    // name joins that one's other names, its notes are added after that one's, its coordinates are copied to that one when it
    // has none, and it is deleted with a pointer to it. A name the one that stays already has is dropped, not copied.
    public async Task MergeAsync(Actor actor, Guid placeId, Guid intoPlaceId, CancellationToken ct)
    {
        await writer.RunAsync(
            actor,
            async ct =>
            {
                if (placeId == intoPlaceId || (await ReadQueries.PlacesUpFromAsync(db, intoPlaceId, ct)).Any(p => p.Id == placeId))
                {
                    throw new WriteRejectedException("invalid_merge", "A place cannot be merged into itself or into a place below it.");
                }

                Place? place = await db.Places.AsNoTracking().FirstOrDefaultAsync(p => p.Id == placeId, ct);
                Place? into = await db.Places.AsNoTracking().FirstOrDefaultAsync(p => p.Id == intoPlaceId, ct);
                if (place is null || into is null)
                {
                    // The write refuses an unknown place with its own error.
                    await writes.MergePlaceAsync(placeId, intoPlaceId, ct);
                    return;
                }

                List<Guid> factIds = await db.Facts.AsNoTracking().Where(f => f.PlaceId == placeId).OrderBy(f => f.Id).Select(f => f.Id).ToListAsync(ct);
                List<Guid> childIds = await db.Places.AsNoTracking().Where(p => p.ParentPlaceId == placeId).OrderBy(p => p.Id).Select(p => p.Id).ToListAsync(ct);
                List<PlaceName> names = await db.PlaceNames.AsNoTracking().Where(n => n.PlaceId == placeId).OrderBy(n => n.Order).ThenBy(n => n.Id).ToListAsync(ct);
                List<PlaceName> keptNames = await db.PlaceNames.AsNoTracking().Where(n => n.PlaceId == intoPlaceId).ToListAsync(ct);
                HashSet<string> kept = keptNames.Select(n => n.SearchText).Append(into.SearchText).ToHashSet();
                int next = keptNames.Count == 0 ? 0 : keptNames.Max(n => n.Order) + 1;

                foreach (Guid factId in factIds)
                {
                    await writes.MoveFactPlaceAsync(factId, intoPlaceId, ct);
                }

                foreach (Guid childId in childIds)
                {
                    await writes.MovePlaceAsync(childId, intoPlaceId, ct);
                }

                foreach (PlaceName name in names)
                {
                    if (kept.Add(name.SearchText))
                    {
                        await writes.MovePlaceNameAsync(name.Id, intoPlaceId, next++, ct);
                    }
                    else
                    {
                        await writes.DeleteAsync(RecordTypes.PlaceName, name.Id, ct);
                    }
                }

                if (kept.Add(place.SearchText))
                {
                    await writes.CreatePlaceNameAsync(intoPlaceId, place.Name, next, ct);
                }

                string? notes = MergedNotes.Join(into.Notes, place.Notes);
                if (notes != into.Notes && notes?.Length > TextLimits.Notes)
                {
                    throw new WriteRejectedException("invalid_text", $"The two places' notes together are over {TextLimits.Notes} characters; shorten one first.");
                }

                bool copiesCoordinates = into.Latitude is null && place.Latitude is not null;
                if (notes != into.Notes || copiesCoordinates)
                {
                    Place located = copiesCoordinates ? place : into;
                    await writes.UpdatePlaceAsync(intoPlaceId, into.Name, into.ParentPlaceId, notes, located.Latitude, located.Longitude, ct);
                }

                await writes.MergePlaceAsync(placeId, intoPlaceId, ct);
            },
            ct);
    }

    // Null notes clear them, and so do null coordinates. A null list leaves the place's other names as they are. Otherwise the rows no longer listed
    // go first, so a name can move between the main name and the list in one batch, then the place is updated, then the
    // listed names are kept (their spelling or order changed) or created.
    public async Task UpdateAsync(Actor actor, Guid placeId, string name, Guid? parentPlaceId, IReadOnlyList<string>? alternativeNames, string? notes, decimal? latitude, decimal? longitude, CancellationToken ct)
    {
        await writer.RunAsync(
            actor,
            async ct =>
            {
                if (alternativeNames is null)
                {
                    await writes.UpdatePlaceAsync(placeId, name, parentPlaceId, notes, latitude, longitude, ct);
                    return;
                }

                List<string> listed = ListedNames(alternativeNames);
                List<PlaceName> rows = await db.PlaceNames.AsNoTracking().Where(n => n.PlaceId == placeId).OrderBy(n => n.Order).ThenBy(n => n.Id).ToListAsync(ct);
                HashSet<string> kept = listed.Select(TextNormalizer.Normalize).ToHashSet();
                Dictionary<string, PlaceName> byText = rows.GroupBy(r => r.SearchText).ToDictionary(g => g.Key, g => g.First());

                foreach (PlaceName row in rows.Where(r => !kept.Contains(r.SearchText) || byText[r.SearchText] != r))
                {
                    await writes.DeleteAsync(RecordTypes.PlaceName, row.Id, ct);
                }

                await writes.UpdatePlaceAsync(placeId, name, parentPlaceId, notes, latitude, longitude, ct);
                for (int i = 0; i < listed.Count; i++)
                {
                    string listedName = listed[i];
                    if (byText.TryGetValue(TextNormalizer.Normalize(listedName), out PlaceName? existing))
                    {
                        if (existing.Name != listedName || existing.Order != i)
                        {
                            await writes.UpdatePlaceNameAsync(existing.Id, listedName, i, ct);
                        }
                    }
                    else
                    {
                        await writes.CreatePlaceNameAsync(placeId, listedName, i, ct);
                    }
                }
            },
            ct);
    }

    // The names listed, trimmed and without blanks; two of them equal ignoring case and accents are refused.
    private static List<string> ListedNames(IReadOnlyList<string>? names)
    {
        List<string> listed = (names ?? []).Select(n => (n ?? "").Trim()).Where(n => n.Length > 0).ToList();
        if (listed.Select(TextNormalizer.Normalize).Distinct().Count() != listed.Count)
        {
            throw new WriteRejectedException("duplicate_place_name", "A place cannot list the same name twice.");
        }

        return listed;
    }

    // Reads a typed path, most specific name first and separated by commas, against the tree. A name matches a place's
    // main name or any of its alternative names. The top name may be any place of that name, so a path can leave out
    // the levels above it, and each name below it must be a child of the one before. Only the readings that get
    // furthest down the path are given, those matched by main names at every step before the others; a path whose
    // top name no place has is read as all new.
    public async Task<PlacePathMatches> MatchPathAsync(Actor actor, string path, CancellationToken ct)
    {
        IReadOnlyList<PathReading> readings = await ReadPathAsync(path, ct);
        List<PlacePathMatch> matches = readings
            .Select(r => new PlacePathMatch(r.Deepest?.Id, new UntrustedPlacePath(r.PlaceNames, r.NewNames, r.WrittenAs)))
            .ToList();
        return projection.Project(await audience.ForAsync(actor, ct), new PlacePathMatches(matches))!;
    }

    // The readings of a typed path, unprojected and in the order they are given: the deepest ones, those matched by
    // main names at every step first, then the older top, then the top's ID. A path whose top name no place has gives
    // one reading with no place and every name new.
    internal async Task<IReadOnlyList<PathReading>> ReadPathAsync(string path, CancellationToken ct)
    {
        string[] topDown = SplitPath(path).Reverse().ToArray();
        string[] normalized = topDown.Select(TextNormalizer.Normalize).ToArray();

        List<Place> tops = await db.Places.AsNoTracking()
            .Where(p => p.SearchText == normalized[0] || db.PlaceNames.Any(n => n.PlaceId == p.Id && n.SearchText == normalized[0]))
            .OrderByDescending(p => p.SearchText == normalized[0])
            .ThenBy(p => p.CreatedAt)
            .ThenBy(p => p.Id)
            .Take(MaxPathMatches)
            .ToListAsync(ct);
        List<(Place Top, Place Deepest, int Depth, string? WrittenAs, bool MainNamesOnly)> reached = [];
        foreach (Place top in tops)
        {
            Place deepest = top;
            int depth = 1;
            bool mainNamesOnly = top.SearchText == normalized[0];
            bool lastByMainName = mainNamesOnly;
            while (depth < normalized.Length)
            {
                string step = normalized[depth];
                Guid parentId = deepest.Id;
                Place? child = await db.Places.AsNoTracking()
                    .Where(p => p.ParentPlaceId == parentId && (p.SearchText == step || db.PlaceNames.Any(n => n.PlaceId == p.Id && n.SearchText == step)))
                    .OrderByDescending(p => p.SearchText == step)
                    .ThenBy(p => p.CreatedAt)
                    .ThenBy(p => p.Id)
                    .FirstOrDefaultAsync(ct);
                if (child is null)
                {
                    break;
                }

                deepest = child;
                lastByMainName = child.SearchText == step;
                mainNamesOnly &= lastByMainName;
                depth++;
            }

            string? writtenAs = lastByMainName
                ? null
                : await db.PlaceNames.AsNoTracking()
                    .Where(n => n.PlaceId == deepest.Id && n.SearchText == normalized[depth - 1])
                    .OrderBy(n => n.Order)
                    .ThenBy(n => n.Id)
                    .Select(n => n.Name)
                    .FirstOrDefaultAsync(ct);
            reached.Add((top, deepest, depth, writtenAs, mainNamesOnly));
        }

        if (reached.Count == 0)
        {
            return [new PathReading(null, [], topDown, null, false)];
        }

        int furthest = reached.Max(r => r.Depth);
        var best = reached
            .Where(r => r.Depth == furthest)
            .OrderByDescending(r => r.MainNamesOnly)
            .ThenBy(r => r.Top.CreatedAt)
            .ThenBy(r => r.Top.Id)
            .ToList();
        Dictionary<Guid, IReadOnlyList<string>> above = await ReadQueries.NamesUpFromAsync(db, best.Select(r => (Guid?)r.Deepest.Id), ct);
        return best
            .Select(r => new PathReading(r.Deepest, above[r.Deepest.Id], topDown[r.Depth..], r.WrittenAs, r.MainNamesOnly))
            .ToList();
    }

    // One way a path reads against the tree: the deepest place that exists (none when the top name matched nothing),
    // its name and those above it, the names still to create below it, the alternative name it was matched through
    // when its own step did not match its main name, and whether every step matched a main name.
    internal sealed record PathReading(Place? Deepest, IReadOnlyList<string> PlaceNames, IReadOnlyList<string> NewNames, string? WrittenAs, bool MainNamesOnly);

    // Creates a chain of places in one batch, each inside the one before and the first inside the parent given, or at
    // the top. The other names, notes and coordinates are the last one's, and so is the ID answered.
    public async Task<CreatePlaceResult> CreatePathAsync(
        Actor actor,
        Guid? parentPlaceId,
        IReadOnlyList<string> names,
        CancellationToken ct,
        IReadOnlyList<string>? alternativeNames = null,
        string? notes = null,
        decimal? latitude = null,
        decimal? longitude = null)
    {
        CheckPathLength(names);

        (Guid? batchId, Guid last) = await writer.RunAsync(
            actor,
            async ct =>
            {
                Guid? parent = parentPlaceId;
                foreach (string? listed in names.SkipLast(1))
                {
                    parent = await writes.CreatePlaceAsync((listed ?? "").Trim(), parent, null, null, null, ct);
                }

                return await AddNewPlaceAsync(writes, (names[^1] ?? "").Trim(), parent, alternativeNames, notes, ct, latitude, longitude);
            },
            ct);
        return new CreatePlaceResult(batchId ?? throw new InvalidOperationException("The write saved nothing."), last);
    }

    internal static void CheckPathLength(IReadOnlyList<string>? names)
    {
        if (names is null || names.Count is 0 or > MaxPathLength)
        {
            throw new WriteRejectedException("invalid_value", $"A path needs from 1 to {MaxPathLength} place names.");
        }
    }

    // The names of a typed path, most specific first, with blank ones dropped.
    private static string[] SplitPath(string path)
    {
        string[] parts = path.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length is 0 or > MaxPathLength)
        {
            throw new WriteRejectedException("invalid_value", $"A path needs from 1 to {MaxPathLength} place names, separated by commas.");
        }

        if (parts.Any(p => p.Length > TextLimits.Short))
        {
            throw new WriteRejectedException("invalid_value", $"A place name can be at most {TextLimits.Short} characters.");
        }

        return parts;
    }
}

public sealed record NewPlace(
    string Name, Guid? ParentPlaceId = null, IReadOnlyList<string>? AlternativeNames = null, string? Notes = null, decimal? Latitude = null, decimal? Longitude = null);

// The changes to a place's notes and coordinates; null keeps what is stored, and notes or coordinates listed in Clear empties them.
public sealed record PlacePatch(string? Notes = null, decimal? Latitude = null, decimal? Longitude = null, IReadOnlyList<string>? Clear = null);

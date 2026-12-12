using Kapwa.Core.Model;
using Kapwa.Core.Reads;
using Kapwa.Core.Writes;

using Microsoft.EntityFrameworkCore;

namespace Kapwa.Core.Services;

public class PlaceService(TreeWriter writer, TreeWrites writes, KapwaDbContext db, IReadProjection projection)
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

        return projection.Project(actor, new PlacePageView(place.Id, place.Version, new UntrustedPlaceNames(place.Name, alternativeNames), ancestors, children, facts.Count, factViews, personCounts.GetValueOrDefault(placeId), citationCount));
    }

    // The live place a merged place's ID now leads to, or null when the ID is of no merged place.
    public Task<Guid?> MergedIntoAsync(Guid placeId, CancellationToken ct) => ReadQueries.MergedPlaceAsync(db, placeId, ct);

    // How many people the facts at each place name in a role other than parent; a place with none has no item.
    private async Task<Dictionary<Guid, int>> PersonCountsAsync(Guid[] placeIds, CancellationToken ct) =>
        await db.FactParticipants.AsNoTracking()
            .Where(p => p.Role != Vocabulary.Parent)
            .Join(db.Facts.Where(f => f.PlaceId != null && placeIds.Contains(f.PlaceId.Value)), p => p.FactId, f => f.Id, (p, f) => new { PlaceId = f.PlaceId!.Value, p.PersonId })
            .GroupBy(x => x.PlaceId)
            .Select(g => new { PlaceId = g.Key, Count = g.Select(x => x.PersonId).Distinct().Count() })
            .ToDictionaryAsync(g => g.PlaceId, g => g.Count, ct);

    public async Task<Guid> CreateAsync(Actor actor, string name, Guid? parentPlaceId, IReadOnlyList<string>? alternativeNames, CancellationToken ct)
    {
        WritePlan plan = new();
        AddNewPlace(plan, writes, PlaceRef, name, parentPlaceId, alternativeNames);
        await writer.RunAsync(actor, plan.RunAsync, ct);
        return plan.Ids[PlaceRef];
    }

    // Adds the steps that create a place under the key given, then its other names in the order listed.
    internal static void AddNewPlace(WritePlan plan, TreeWrites writes, string reference, string name, Guid? parentPlaceId, IReadOnlyList<string>? alternativeNames)
    {
        List<string> others = ListedNames(alternativeNames);
        plan.Add(async ct => plan.Ids[reference] = await writes.CreatePlaceAsync(name, parentPlaceId, ct));
        for (int i = 0; i < others.Count; i++)
        {
            string other = others[i];
            int order = i;
            plan.Add(ct => writes.CreatePlaceNameAsync(plan.Ids[reference], other, order, ct));
        }
    }

    // Deletes a place nothing is in, with its other names: they go first so the check that nothing uses the place passes.
    public async Task DeleteAsync(Actor actor, Guid placeId, CancellationToken ct)
    {
        await writer.RunAsync(
            actor,
            async ct =>
            {
                List<Guid> nameIds = await db.PlaceNames.AsNoTracking().Where(n => n.PlaceId == placeId).OrderBy(n => n.Order).ThenBy(n => n.Id).Select(n => n.Id).ToListAsync(ct);
                WritePlan plan = new();
                foreach (Guid nameId in nameIds)
                {
                    plan.Add(ct => writes.DeleteAsync(RecordTypes.PlaceName, nameId, ct));
                }

                plan.Add(ct => writes.DeleteAsync(RecordTypes.Place, placeId, ct));
                await plan.RunAsync(ct);
            },
            ct);
    }

    // Merges a place into another in one batch: its facts, child places and names move to the one that stays, its main
    // name joins that one's other names, and it is deleted with a pointer to it. A name the one that stays already has
    // is dropped, not copied.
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

                WritePlan plan = new();
                foreach (Guid factId in factIds)
                {
                    plan.Add(ct => writes.MoveFactPlaceAsync(factId, intoPlaceId, ct));
                }

                foreach (Guid childId in childIds)
                {
                    plan.Add(ct => writes.MovePlaceAsync(childId, intoPlaceId, ct));
                }

                foreach (PlaceName name in names)
                {
                    Guid nameId = name.Id;
                    if (kept.Add(name.SearchText))
                    {
                        int order = next++;
                        plan.Add(ct => writes.MovePlaceNameAsync(nameId, intoPlaceId, order, ct));
                    }
                    else
                    {
                        plan.Add(ct => writes.DeleteAsync(RecordTypes.PlaceName, nameId, ct));
                    }
                }

                if (kept.Add(place.SearchText))
                {
                    int order = next;
                    plan.Add(ct => writes.CreatePlaceNameAsync(intoPlaceId, place.Name, order, ct));
                }

                plan.Add(ct => writes.MergePlaceAsync(placeId, intoPlaceId, ct));
                await plan.RunAsync(ct);
            },
            ct);
    }

    // A null list leaves the place's other names as they are. Otherwise the rows no longer listed go first, so a name
    // can move between the main name and the list in one batch, then the place is updated, then the listed names are
    // kept (their spelling or order changed) or created.
    public async Task UpdateAsync(Actor actor, Guid placeId, string name, Guid? parentPlaceId, IReadOnlyList<string>? alternativeNames, CancellationToken ct)
    {
        await writer.RunAsync(
            actor,
            async ct =>
            {
                Func<CancellationToken, Task> update = ct => writes.UpdatePlaceAsync(placeId, name, parentPlaceId, ct);
                WritePlan plan = new();
                if (alternativeNames is null)
                {
                    plan.Add(update);
                    await plan.RunAsync(ct);
                    return;
                }

                List<string> listed = ListedNames(alternativeNames);
                List<PlaceName> rows = await db.PlaceNames.AsNoTracking().Where(n => n.PlaceId == placeId).OrderBy(n => n.Order).ThenBy(n => n.Id).ToListAsync(ct);
                HashSet<string> kept = listed.Select(TextNormalizer.Normalize).ToHashSet();
                Dictionary<string, PlaceName> byText = rows.GroupBy(r => r.SearchText).ToDictionary(g => g.Key, g => g.First());

                foreach (PlaceName row in rows.Where(r => !kept.Contains(r.SearchText) || byText[r.SearchText] != r))
                {
                    Guid rowId = row.Id;
                    plan.Add(ct => writes.DeleteAsync(RecordTypes.PlaceName, rowId, ct));
                }

                plan.Add(update);
                for (int i = 0; i < listed.Count; i++)
                {
                    string listedName = listed[i];
                    int order = i;
                    if (byText.TryGetValue(TextNormalizer.Normalize(listedName), out PlaceName? row))
                    {
                        if (row.Name != listedName || row.Order != order)
                        {
                            Guid existingId = row.Id;
                            plan.Add(ct => writes.UpdatePlaceNameAsync(existingId, listedName, order, ct));
                        }
                    }
                    else
                    {
                        plan.Add(ct => writes.CreatePlaceNameAsync(placeId, listedName, order, ct));
                    }
                }

                await plan.RunAsync(ct);
    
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
        return projection.Project(actor, new PlacePathMatches(matches));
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
    // the top. Answers the last one's ID.
    public async Task<Guid> CreatePathAsync(Actor actor, Guid? parentPlaceId, IReadOnlyList<string> names, CancellationToken ct)
    {
        if (names.Count is 0 or > MaxPathLength)
        {
            throw new WriteRejectedException("invalid_value", $"A path needs from 1 to {MaxPathLength} place names.");
        }

        WritePlan plan = new();
        PlanId? parent = parentPlaceId is { } parentId ? new PlanId(parentId, null) : null;
        for (int i = 0; i < names.Count; i++)
        {
            string reference = $"{PlaceRef}{i}";
            string name = (names[i] ?? "").Trim();
            PlanId? parentOfThis = parent;
            plan.Add(async ct => plan.Ids[reference] = await writes.CreatePlaceAsync(name, parentOfThis?.Resolve(plan), ct));
            parent = new PlanId(null, reference);
        }

        await writer.RunAsync(actor, plan.RunAsync, ct);
        return plan.Ids[$"{PlaceRef}{names.Count - 1}"];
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
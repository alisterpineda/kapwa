using Kapwa.Core.Model;

using Microsoft.EntityFrameworkCore;

namespace Kapwa.Core.Reads;

// What a box in the tree says about a person: the first name, sex, preferred birth and death, the birthplace
// and their photo. Shared by the pedigree and the descendants reads.
public class TreePeopleReader(KapwaDbContext db)
{
    public async Task<Dictionary<Guid, TreePersonView>> ReadAsync(Guid[] personIds, CancellationToken ct)
    {
        Dictionary<Guid, string> sexes = await ReadQueries.SexesAsync(db, personIds, ct);
        Dictionary<Guid, string?> firstNames = await ReadQueries.FirstNamesAsync(db, personIds, ct);
        Dictionary<Guid, (Fact? Birth, Fact? Death)> lives = await ReadQueries.PreferredLifeFactsAsync(db, personIds, ct);
        Guid[] birthPlaceIds = lives.Values.Where(l => l.Birth?.PlaceId is not null).Select(l => l.Birth!.PlaceId!.Value).Distinct().ToArray();
        Dictionary<Guid, string> placeNames = await db.Places.AsNoTracking()
            .Where(p => birthPlaceIds.Contains(p.Id))
            .ToDictionaryAsync(p => p.Id, p => p.Name, ct);
        Dictionary<Guid, string> photoKeys = await db.Persons.AsNoTracking()
            .Where(p => personIds.Contains(p.Id) && p.PhotoKey != null)
            .ToDictionaryAsync(p => p.Id, p => p.PhotoKey!, ct);

        return sexes.Keys.ToDictionary(
            id => id,
            id =>
            {
                lives.TryGetValue(id, out (Fact? Birth, Fact? Death) life);
                return new TreePersonView(
                    id,
                    sexes[id],
                    new UntrustedName(firstNames.GetValueOrDefault(id)),
                    ReadQueries.ViewLife(life.Birth, life.Death),
                    life.Birth?.PlaceId is { } placeId && placeNames.TryGetValue(placeId, out string? name) ? new UntrustedPlaceName(name) : null,
                    photoKeys.GetValueOrDefault(id));
            });
    }
}

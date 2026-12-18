using Kapwa.Core.Model;

using Microsoft.EntityFrameworkCore;

namespace Kapwa.Core.Reads;

// What a box in the tree says about a person: the first name, sex, preferred birth and death, the birthplace, how
// many of the person's facts and relationships are cited, and their photo. Shared by the pedigree and the descendants reads.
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
        Dictionary<Guid, (int FactsAndRelationships, int Cited)> counts = await CountFactsAndRelationshipsAsync(personIds, ct);
        Dictionary<Guid, string> photoKeys = await db.Persons.AsNoTracking()
            .Where(p => personIds.Contains(p.Id) && p.PhotoKey != null)
            .ToDictionaryAsync(p => p.Id, p => p.PhotoKey!, ct);

        return sexes.Keys.ToDictionary(
            id => id,
            id =>
            {
                lives.TryGetValue(id, out (Fact? Birth, Fact? Death) life);
                (int factsAndRelationships, int cited) = counts.GetValueOrDefault(id);
                return new TreePersonView(
                    id,
                    sexes[id],
                    new UntrustedName(firstNames.GetValueOrDefault(id)),
                    ReadQueries.ViewLife(life.Birth, life.Death),
                    life.Birth?.PlaceId is { } placeId && placeNames.TryGetValue(placeId, out string? name) ? new UntrustedPlaceName(name) : null,
                    factsAndRelationships,
                    cited,
                    photoKeys.GetValueOrDefault(id));
            });
    }

    // Each person's facts and relationships as the person read lists them: the facts they take part in, in any role, and the
    // relationships they are either side of; and how many of those have at least one citation link.
    private async Task<Dictionary<Guid, (int FactsAndRelationships, int Cited)>> CountFactsAndRelationshipsAsync(Guid[] personIds, CancellationToken ct)
    {
        IQueryable<CitationLink> shownLinks = ReadQueries.ShownCitationLinks(db);
        var facts = await ReadQueries.FactsOf(db, personIds)
            .SelectMany(f => db.FactParticipants
                .Where(p => p.FactId == f.Id && personIds.Contains(p.PersonId))
                .Select(p => new { p.PersonId, FactId = f.Id, Cited = shownLinks.Any(l => l.FactId == f.Id) }))
            .Distinct()
            .ToListAsync(ct);
        var relationships = await ReadQueries.RelationshipsOf(db, personIds)
            .Select(r => new { r.Id, r.FromPersonId, r.ToPersonId, Cited = shownLinks.Any(l => l.RelationshipId == r.Id) })
            .ToListAsync(ct);

        Dictionary<Guid, (int FactsAndRelationships, int Cited)> counts = [];
        void Count(Guid personId, bool cited)
        {
            (int soFar, int citedSoFar) = counts.GetValueOrDefault(personId);
            counts[personId] = (soFar + 1, citedSoFar + (cited ? 1 : 0));
        }

        foreach (var fact in facts)
        {
            Count(fact.PersonId, fact.Cited);
        }

        foreach (var relationship in relationships)
        {
            if (personIds.Contains(relationship.FromPersonId))
            {
                Count(relationship.FromPersonId, relationship.Cited);
            }

            if (relationship.ToPersonId != relationship.FromPersonId && personIds.Contains(relationship.ToPersonId))
            {
                Count(relationship.ToPersonId, relationship.Cited);
            }
        }

        return counts;
    }
}

using Kapwa.Core.Model;
using Kapwa.Core.Reads;

using Microsoft.EntityFrameworkCore;

namespace Kapwa.Core.Services;

public class PedigreeService(KapwaDbContext db, IReadProjection projection)
{
    // The root counts as the first generation, so four generations make 15 slots.
    private const int Generations = 4;

    private sealed record Slot(int Number, Person Person, int MoreParents);

    public async Task<PedigreeView?> GetAsync(Actor actor, Guid personId, CancellationToken ct)
    {
        Person? root = await db.Persons.AsNoTracking().FirstOrDefaultAsync(p => p.Id == personId, ct);
        if (root is null)
        {
            return null;
        }

        List<Slot> slots = [];
        List<(int Number, Person Person)> generation = [(1, root)];
        for (int round = 1; round <= Generations && generation.Count > 0; round++)
        {
            Guid[] childIds = generation.Select(g => g.Person.Id).ToArray();
            List<Relationship> relationships = await ReadQueries.ParentRelationships(db, childIds)
                .Where(r => db.Persons.Any(p => p.Id == r.FromPersonId))
                .ToListAsync(ct);
            Guid[] parentIds = relationships.Select(r => r.FromPersonId).Distinct().ToArray();
            Dictionary<Guid, Person> parents = await db.Persons.AsNoTracking()
                .Where(p => parentIds.Contains(p.Id))
                .ToDictionaryAsync(p => p.Id, ct);

            List<(int Number, Person Person)> next = [];
            foreach ((int number, Person child) in generation)
            {
                List<Relationship> ofChild = relationships.Where(r => r.ToPersonId == child.Id).ToList();
                // A step, foster or guardian parent is never drawn. OrderBy is stable, so within one type the
                // parents keep the query's order, and a parent related twice counts once at their best rank.
                List<(Person Parent, int Rank)> candidates = ofChild
                    .Where(r => TypeRank(r.RelationshipType) is not null)
                    .Select(r => (Parent: parents[r.FromPersonId], Rank: TypeRank(r.RelationshipType)!.Value))
                    .OrderBy(c => c.Rank)
                    .DistinctBy(c => c.Parent.Id)
                    .ToList();
                (Person? father, Person? mother) = ChooseParents(candidates);
                int picked = (father is null ? 0 : 1) + (mother is null ? 0 : 1);
                int related = ofChild.Select(r => r.FromPersonId).Distinct().Count();
                slots.Add(new Slot(number, child, related - picked));
                if (round < Generations)
                {
                    if (father is not null)
                    {
                        next.Add((number * 2, father));
                    }

                    if (mother is not null)
                    {
                        next.Add((number * 2 + 1, mother));
                    }
                }
            }

            generation = next;
        }

        Guid[] slotPersonIds = slots.Select(s => s.Person.Id).Distinct().ToArray();
        Dictionary<Guid, string?> firstNames = await ReadQueries.FirstNamesAsync(db, slotPersonIds, ct);
        Dictionary<Guid, (Fact? Birth, Fact? Death)> lives = await ReadQueries.PreferredLifeFactsAsync(db, slotPersonIds, ct);
        Guid[] birthPlaceIds = lives.Values.Where(l => l.Birth?.PlaceId is not null).Select(l => l.Birth!.PlaceId!.Value).Distinct().ToArray();
        Dictionary<Guid, string> placeNames = await db.Places.AsNoTracking()
            .Where(p => birthPlaceIds.Contains(p.Id))
            .ToDictionaryAsync(p => p.Id, p => p.Name, ct);
        Dictionary<Guid, (int Conclusions, int Cited)> counts = await CountConclusionsAsync(slotPersonIds, ct);

        List<PedigreeSlotView> views = slots
            .OrderBy(s => s.Number)
            .Select(s =>
            {
                Guid id = s.Person.Id;
                lives.TryGetValue(id, out (Fact? Birth, Fact? Death) life);
                (int conclusions, int cited) = counts.GetValueOrDefault(id);
                return new PedigreeSlotView(
                    s.Number, id, s.Person.Sex, s.MoreParents, new UntrustedName(firstNames.GetValueOrDefault(id)),
                    ReadQueries.ViewLife(life.Birth, life.Death),
                    life.Birth?.PlaceId is { } placeId && placeNames.TryGetValue(placeId, out string? name) ? new UntrustedPlaceName(name) : null,
                    conclusions,
                    cited);
            })
            .ToList();
        return projection.Project(actor, new PedigreeView(root.Id, views));
    }

    // Each person's conclusions as the person read lists them: the facts they take part in, in any role, and the
    // relationships they are either side of; and how many of those have at least one citation link.
    private async Task<Dictionary<Guid, (int Conclusions, int Cited)>> CountConclusionsAsync(Guid[] personIds, CancellationToken ct)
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

        Dictionary<Guid, (int Conclusions, int Cited)> counts = [];
        void Count(Guid personId, bool cited)
        {
            (int conclusions, int citedSoFar) = counts.GetValueOrDefault(personId);
            counts[personId] = (conclusions + 1, citedSoFar + (cited ? 1 : 0));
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

    // Ancestry follows birth, then adopted, then unknown; any other type is not drawn.
    private static int? TypeRank(string relationshipType) => relationshipType switch
    {
        Vocabulary.Birth => 0,
        Vocabulary.Adopted => 1,
        Vocabulary.Unknown => 2,
        _ => null,
    };

    // The slots are filled one type at a time, so a parent of a later type never takes a slot a parent of an
    // earlier type could fill. Within one type the first male parent is the father and the first female the
    // mother; parents of any other sex take whichever slot is still free, father first. The candidates arrive
    // by rank, then in their order.
    private static (Person? Father, Person? Mother) ChooseParents(List<(Person Parent, int Rank)> candidates)
    {
        Person? father = null;
        Person? mother = null;
        foreach (IGrouping<int, (Person Parent, int Rank)> type in candidates.GroupBy(c => c.Rank))
        {
            List<Person> ofType = type.Select(c => c.Parent).ToList();
            father ??= ofType.FirstOrDefault(p => p.Sex == Vocabulary.Male);
            mother ??= ofType.FirstOrDefault(p => p.Sex == Vocabulary.Female);
            foreach (Person other in ofType.Where(p => p.Sex != Vocabulary.Male && p.Sex != Vocabulary.Female))
            {
                if (father is null)
                {
                    father = other;
                }
                else if (mother is null)
                {
                    mother = other;
                }
            }
        }

        return (father, mother);
    }
}
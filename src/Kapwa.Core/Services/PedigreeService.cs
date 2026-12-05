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
            List<Relationship> relationships = await db.Relationships.AsNoTracking()
                .Where(r => r.Kind == Vocabulary.ParentChild
                    && childIds.Contains(r.ToPersonId)
                    && r.Status != Vocabulary.Disproven
                    && db.Persons.Any(p => p.Id == r.FromPersonId))
                .OrderBy(r => r.Order)
                .ThenBy(r => r.Id)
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
                List<Person> candidates = ofChild
                    .Where(r => TypeRank(r.RelationshipType) is not null)
                    .OrderBy(r => TypeRank(r.RelationshipType))
                    .Select(r => parents[r.FromPersonId])
                    .DistinctBy(p => p.Id)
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

        Dictionary<Guid, string?> firstNames = await ReadQueries.FirstNamesAsync(db, slots.Select(s => s.Person.Id).Distinct().ToArray(), ct);
        List<PedigreeSlotView> views = slots
            .OrderBy(s => s.Number)
            .Select(s => new PedigreeSlotView(s.Number, s.Person.Id, s.Person.Sex, s.MoreParents, new UntrustedName(firstNames.GetValueOrDefault(s.Person.Id))))
            .ToList();
        return projection.Project(actor, new PedigreeView(root.Id, views));
    }

    // Ancestry follows birth, then adopted, then unknown; any other type is not drawn.
    private static int? TypeRank(string relationshipType) => relationshipType switch
    {
        Vocabulary.Birth => 0,
        Vocabulary.Adopted => 1,
        Vocabulary.Unknown => 2,
        _ => null,
    };

    // The first male parent is the father and the first female the mother; parents of any other sex take
    // whichever slot is still free, father first. The candidates arrive in their order.
    private static (Person? Father, Person? Mother) ChooseParents(List<Person> candidates)
    {
        Person? father = candidates.FirstOrDefault(p => p.Sex == Vocabulary.Male);
        Person? mother = candidates.FirstOrDefault(p => p.Sex == Vocabulary.Female);
        foreach (Person other in candidates.Where(p => p.Sex != Vocabulary.Male && p.Sex != Vocabulary.Female))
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

        return (father, mother);
    }
}
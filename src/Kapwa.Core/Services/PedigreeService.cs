using Kapwa.Core.Model;
using Kapwa.Core.Reads;

using Microsoft.EntityFrameworkCore;

namespace Kapwa.Core.Services;

public class PedigreeService(KapwaDbContext db, TreeService trees, IReadProjection projection)
{
    // The root counts as the first generation, so four generations make 15 slots.
    private const int Generations = 4;

    private sealed record Slot(int Number, Person Person, int MoreParents);

    public async Task<PedigreeView?> GetAsync(Actor actor, Guid treeId, Guid personId, CancellationToken ct)
    {
        if (await trees.GetAsync(actor, treeId, ct) is null)
        {
            return null;
        }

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
                List<Person> candidates = relationships
                    .Where(r => r.ToPersonId == child.Id)
                    .Select(r => parents[r.FromPersonId])
                    .DistinctBy(p => p.Id) // a parent related twice to the child is one parent
                    .ToList();
                (Person? father, Person? mother) = ChooseParents(candidates);
                int picked = (father is null ? 0 : 1) + (mother is null ? 0 : 1);
                slots.Add(new Slot(number, child, candidates.Count - picked));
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
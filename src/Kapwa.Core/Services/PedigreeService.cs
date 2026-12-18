using Kapwa.Core.Model;
using Kapwa.Core.Reads;
using Kapwa.Core.Writes;

using Microsoft.EntityFrameworkCore;

namespace Kapwa.Core.Services;

public class PedigreeService(KapwaDbContext db, IReadProjection projection, ReadAudience audience, TreePeopleReader people)
{
    // The root counts as the first generation, so four generations make 15 slots.
    public const int DefaultGenerations = 4;
    public const int MaxGenerations = 8;

    private sealed record Slot(long Number, Person Person, int MoreParents, bool ParentsBeyond);

    public async Task<PedigreeView?> GetAsync(Actor actor, Guid personId, int generations, CancellationToken ct)
    {
        if (generations is < 1 or > MaxGenerations)
        {
            throw new WriteRejectedException("invalid_generations", $"A pedigree reads 1 to {MaxGenerations} generations.");
        }

        Person? root = await db.Persons.AsNoTracking().FirstOrDefaultAsync(p => p.Id == personId, ct);
        AudienceRules rules = await audience.ForAsync(actor, ct);
        if (root is null || rules.IsHidden(root.Id))
        {
            return null;
        }

        List<Slot> slots = [];
        List<(long Number, Person Person)> generation = [(1, root)];
        for (int round = 1; round <= generations && generation.Count > 0; round++)
        {
            Guid[] childIds = generation.Select(g => g.Person.Id).ToArray();
            List<Relationship> relationships = await ReadQueries.ParentRelationships(db, childIds)
                .Where(r => db.Persons.Any(p => p.Id == r.FromPersonId))
                .ToListAsync(ct);
            // A parent the audience cannot follow is left out with every line above them, and is not counted as another
            // parent; a root the audience cannot follow is drawn alone.
            relationships = relationships.Where(r => !rules.Unlinked(r.FromPersonId) && !rules.Unlinked(r.ToPersonId)).ToList();
            Guid[] parentIds = relationships.Select(r => r.FromPersonId).Distinct().ToArray();
            Dictionary<Guid, Person> parents = await db.Persons.AsNoTracking()
                .Where(p => parentIds.Contains(p.Id))
                .ToDictionaryAsync(p => p.Id, ct);

            List<(long Number, Person Person)> next = [];
            foreach ((long number, Person child) in generation)
            {
                List<Relationship> ofChild = relationships.Where(r => r.ToPersonId == child.Id).ToList();
                // A step, foster or guardian parent is never drawn. OrderBy is stable, so within one type the
                // parents keep the query's order, and a parent related twice counts once at their best rank.
                List<(Person Parent, int Rank)> candidates = ofChild
                    .Where(r => Lineage.Follows(r.RelationshipType))
                    .Select(r => (Parent: parents[r.FromPersonId], Rank: Lineage.TypeRank(r.RelationshipType)!.Value))
                    .OrderBy(c => c.Rank)
                    .DistinctBy(c => c.Parent.Id)
                    .ToList();
                (Person? father, Person? mother) = Lineage.ChooseParents(candidates);
                int picked = (father is null ? 0 : 1) + (mother is null ? 0 : 1);
                int related = ofChild.Select(r => r.FromPersonId).Distinct().Count();
                bool lastRound = round == generations;
                slots.Add(new Slot(number, child, related - picked, lastRound && picked > 0));
                if (!lastRound)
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

        Dictionary<Guid, TreePersonView> summaries = await people.ReadAsync(slots.Select(s => s.Person.Id).Distinct().ToArray(), ct);
        List<PedigreeSlotView> views = slots
            .OrderBy(s => s.Number)
            .Select(s =>
            {
                TreePersonView person = summaries[s.Person.Id];
                return new PedigreeSlotView(
                    s.Number, person.PersonId, person.Sex, s.MoreParents, person.Untrusted,
                    person.Life, person.BirthPlace, person.FactsAndRelationships, person.Cited, s.ParentsBeyond, person.PhotoKey);
            })
            .ToList();
        return projection.Project(rules, new PedigreeView(root.Id, views));
    }
}

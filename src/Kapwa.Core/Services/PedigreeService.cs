using Kapwa.Core.Model;
using Kapwa.Core.Reads;
using Kapwa.Core.Writes;

using Microsoft.EntityFrameworkCore;

namespace Kapwa.Core.Services;

public class PedigreeService(KapwaDbContext db, IReadProjection projection, ReadAudience audience, TreePeopleReader people, DrawnParentsReader parents)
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
        Dictionary<Guid, DrawnParents> drawnOf = [];
        List<(long Number, Person Person)> generation = [(1, root)];
        for (int round = 1; round <= generations && generation.Count > 0; round++)
        {
            Dictionary<Guid, DrawnParents> drawn = await parents.ReadAsync(generation.Select(g => g.Person.Id).ToArray(), rules, ct);
            List<(long Number, Person Person)> next = [];
            foreach ((long number, Person child) in generation)
            {
                DrawnParents ofChild = drawn.GetValueOrDefault(child.Id) ?? DrawnParents.None;
                drawnOf[child.Id] = ofChild;
                bool lastRound = round == generations;
                slots.Add(new Slot(number, child, ofChild.Related - ofChild.Count, lastRound && ofChild.Count > 0));
                if (!lastRound)
                {
                    if (ofChild.Father is not null)
                    {
                        next.Add((number * 2, ofChild.Father));
                    }

                    if (ofChild.Mother is not null)
                    {
                        next.Add((number * 2 + 1, ofChild.Mother));
                    }
                }
            }

            generation = next;
        }

        // Counted for the last generation too: its people keep their slot when a later read draws their parents.
        TreeChildren children = await parents.SiblingsAsync(drawnOf, rules, ct);
        Dictionary<long, Guid> personAt = slots.ToDictionary(s => s.Number, s => s.Person.Id);
        Dictionary<Guid, TreePersonView> summaries = await people.ReadAsync(slots.Select(s => s.Person.Id).Distinct().ToArray(), ct);
        List<PedigreeSlotView> views = slots
            .OrderBy(s => s.Number)
            .Select(s =>
            {
                TreePersonView person = summaries[s.Person.Id];
                return new PedigreeSlotView(
                    s.Number, person.PersonId, person.Sex, s.MoreParents, person.Untrusted,
                    person.Life, person.BirthPlace, person.FactsAndRelationships, person.Cited, s.ParentsBeyond, person.PhotoKey, children.Siblings[s.Person.Id].Count,
                    s.Number == 1 ? 0 : children.OtherChildren(s.Person.Id, personAt[s.Number / 2]));
            })
            .ToList();
        return projection.Project(rules, new PedigreeView(root.Id, views));
    }
}

using Kapwa.Core.Model;

namespace Kapwa.Core.Reads;

// The vocabulary's rule for any walk of ancestors or descendants: follow birth, then adopted, then unknown, using the
// order only within one type, and never follow step, foster or guardian. Disproven relationships are never read, since
// ReadQueries.ParentRelationships and ChildRelationships leave them out.
public static class Lineage
{
    // A relationship type's place in the walk, or null when the walk never follows it.
    public static int? TypeRank(string relationshipType) => relationshipType switch
    {
        Vocabulary.Birth => 0,
        Vocabulary.Adopted => 1,
        Vocabulary.Unknown => 2,
        _ => null,
    };

    public static bool Follows(string relationshipType) => TypeRank(relationshipType) is not null;

    // The slots are filled one type at a time, so a parent of a later type never takes a slot a parent of an
    // earlier type could fill. Within one type the first male parent is the father and the first female the
    // mother; parents of any other sex take whichever slot is still free, father first. The candidates arrive
    // by rank, then in their order.
    public static (Person? Father, Person? Mother) ChooseParents(List<(Person Parent, int Rank)> candidates)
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

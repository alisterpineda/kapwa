using Kapwa.Core.Model;

using Microsoft.EntityFrameworkCore;

namespace Kapwa.Core.Reads;

// The parents the tree draws for a person, as Lineage.ChooseParents picks them, and how many parents they are related
// to in all, of any type.
public sealed record DrawnParents(Person? Father, Person? Mother, int Related)
{
    public static readonly DrawnParents None = new(null, null, 0);

    public int Count => (Father is null ? 0 : 1) + (Mother is null ? 0 : 1);

    public IEnumerable<Guid> Ids => new[] { Father?.Id, Mother?.Id }.OfType<Guid>();

    // Whether the tree draws the same parents for both, whichever slot each parent takes.
    public bool SameAs(DrawnParents other) => Count > 0 && Ids.ToHashSet().SetEquals(other.Ids);
}

// Reads the parents the tree draws, and from them a person's siblings in the tree: the other people the tree draws the
// same parents for. Both go by recorded relationships alone: the pedigree adds the parents through a possible match. Shared
// by the pedigree and the siblings reads. It masks no one: the read projection does.
public class DrawnParentsReader(KapwaDbContext db)
{
    // The drawn parents of each child.
    public async Task<Dictionary<Guid, DrawnParents>> ReadAsync(Guid[] childIds, CancellationToken ct)
    {
        List<Relationship> relationships = await ReadQueries.ParentTiesAsync(db, childIds, ct);
        Guid[] parentIds = relationships.Select(r => r.FromPersonId).Distinct().ToArray();
        Dictionary<Guid, Person> parents = await db.Persons.AsNoTracking()
            .Where(p => parentIds.Contains(p.Id))
            .ToDictionaryAsync(p => p.Id, ct);

        Dictionary<Guid, DrawnParents> drawn = [];
        foreach (IGrouping<Guid, Relationship> ofChild in relationships.GroupBy(r => r.ToPersonId))
        {
            // A step, foster or guardian parent is never drawn. OrderBy is stable, so within one type the
            // parents keep the query's order, and a parent related twice counts once at their best rank.
            List<(Person Parent, int Rank)> candidates = ofChild
                .Where(r => Lineage.Follows(r.RelationshipType))
                .Select(r => (Parent: parents[r.FromPersonId], Rank: Lineage.TypeRank(r.RelationshipType)!.Value))
                .OrderBy(c => c.Rank)
                .DistinctBy(c => c.Parent.Id)
                .ToList();
            (Person? father, Person? mother) = Lineage.ChooseParents(candidates);
            drawn[ofChild.Key] = new DrawnParents(father, mother, ofChild.Select(r => r.FromPersonId).Distinct().Count());
        }

        return drawn;
    }

    // The siblings of each person the tree draws parents for, given those parents: every other child of one of them,
    // through a relationship the walk follows, whose own drawn parents are the same. A half-sibling is not one, nor is a
    // child with one more parent drawn than the person has.
    public async Task<Dictionary<Guid, List<Guid>>> SiblingsAsync(IReadOnlyDictionary<Guid, DrawnParents> drawn, CancellationToken ct)
    {
        Guid[] parentIds = drawn.Values.SelectMany(d => d.Ids).Distinct().ToArray();
        ILookup<Guid, Guid> childrenOf = (await ReadQueries.FollowedChildTiesAsync(db, parentIds, ct))
            .ToLookup(r => r.FromPersonId, r => r.ToPersonId);
        Guid[] childIds = childrenOf.SelectMany(c => c).Distinct().ToArray();
        Dictionary<Guid, DrawnParents> drawnOfChildren = await ReadAsync(childIds, ct);

        return drawn.ToDictionary(
            d => d.Key,
            d => d.Value.Ids
                .SelectMany(parentId => childrenOf[parentId])
                .Distinct()
                .Where(childId => childId != d.Key && d.Value.SameAs(drawnOfChildren.GetValueOrDefault(childId) ?? DrawnParents.None))
                .ToList());
    }
}

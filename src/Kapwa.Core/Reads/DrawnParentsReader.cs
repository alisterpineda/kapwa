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

// What SiblingsAsync reads: each person's siblings in the tree, and every child of each drawn parent that a walk follows.
public sealed record TreeChildren(Dictionary<Guid, List<Guid>> Siblings, ILookup<Guid, Guid> ChildrenOf)
{
    // How many children the parent has beyond the child the tree draws them above and that child's siblings: those
    // with another partner, or with no other parent the tree draws.
    public int OtherChildren(Guid parentId, Guid childId) =>
        ChildrenOf[parentId].Distinct().Except([childId, .. Siblings[childId]]).Count();
}

// Reads the parents the tree draws, and from them a person's siblings in the tree: the other people the tree draws the
// same parents for. Shared by the pedigree and the siblings reads.
public class DrawnParentsReader(KapwaDbContext db)
{
    // The drawn parents of each child. A parent the audience cannot follow is left out with every line above them, and
    // is not counted as another parent; a child the audience cannot follow has none.
    public async Task<Dictionary<Guid, DrawnParents>> ReadAsync(Guid[] childIds, AudienceRules rules, CancellationToken ct)
    {
        List<Relationship> relationships = await ReadQueries.ParentRelationships(db, childIds)
            .Where(r => db.Persons.Any(p => p.Id == r.FromPersonId))
            .ToListAsync(ct);
        relationships = relationships.Where(r => !rules.Unlinked(r.FromPersonId) && !rules.Unlinked(r.ToPersonId)).ToList();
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
    // child with one more parent drawn than the person has. The audience's rules apply as in ReadAsync.
    public async Task<TreeChildren> SiblingsAsync(IReadOnlyDictionary<Guid, DrawnParents> drawn, AudienceRules rules, CancellationToken ct)
    {
        Guid[] parentIds = drawn.Values.SelectMany(d => d.Ids).Distinct().ToArray();
        ILookup<Guid, Guid> childrenOf = (await ReadQueries.FollowedChildTiesAsync(db, parentIds, rules, ct))
            .ToLookup(r => r.FromPersonId, r => r.ToPersonId);
        Guid[] childIds = childrenOf.SelectMany(c => c).Distinct().ToArray();
        Dictionary<Guid, DrawnParents> drawnOfChildren = await ReadAsync(childIds, rules, ct);

        Dictionary<Guid, List<Guid>> siblings = drawn.ToDictionary(
            d => d.Key,
            d => d.Value.Ids
                .SelectMany(parentId => childrenOf[parentId])
                .Distinct()
                .Where(childId => childId != d.Key && d.Value.SameAs(drawnOfChildren.GetValueOrDefault(childId) ?? DrawnParents.None))
                .ToList());
        return new TreeChildren(siblings, childrenOf);
    }
}

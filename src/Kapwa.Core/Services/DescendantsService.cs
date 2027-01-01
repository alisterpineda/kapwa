using Kapwa.Core.Model;
using Kapwa.Core.Reads;
using Kapwa.Core.Writes;

using Microsoft.EntityFrameworkCore;

namespace Kapwa.Core.Services;

public class DescendantsService(KapwaDbContext db, IReadProjection projection, ReadAudience audience, TreePeopleReader people)
{
    // The generations below the person: one reads their children.
    public const int DefaultGenerations = 1;
    public const int MaxGenerations = 4;

    public const string CoupleFamily = "couple";
    public const string CoParentsFamily = "coParents";
    public const string UnrecordedFamily = "unrecorded";

    public async Task<DescendantsView?> GetAsync(Actor actor, Guid personId, int generations, CancellationToken ct)
    {
        if (generations is < 1 or > MaxGenerations)
        {
            throw new WriteRejectedException("invalid_generations", $"Descendants are read 1 to {MaxGenerations} generations down.");
        }

        AudienceRules rules = await audience.ForAsync(actor, ct);
        if (!await db.Persons.AnyAsync(p => p.Id == personId, ct))
        {
            return null;
        }

        // Walk down a generation at a time, reading the families of everyone in it and of everyone they may be. The children
        // of the last generation read are only looked up to say whether there are any.
        IReadOnlyDictionary<Guid, FollowedMatch> matches = await PossibleMatches.FollowedAsync(db, rules, ct);
        Dictionary<Guid, List<Guid>> childrenOf = [];
        Dictionary<Guid, List<Guid>> childrenBeyond = [];
        // Everyone whose families are drawn, whether or not they have children: those above the last generation read, and
        // whoever they may be.
        HashSet<Guid> above = [];
        Guid[] level = [personId];
        for (int depth = 1; depth <= generations + 1 && level.Length > 0; depth++)
        {
            Guid[] parents = PossibleMatches.WithOthers(matches, level);
            List<Relationship> ties = await ReadQueries.FollowedChildTiesAsync(db, parents, ct);
            Dictionary<Guid, List<Guid>> found = depth <= generations ? childrenOf : childrenBeyond;
            foreach (IGrouping<Guid, Relationship> ofParent in ties.GroupBy(r => r.FromPersonId))
            {
                found[ofParent.Key] = ofParent.Select(r => r.ToPersonId).Distinct().ToList();
            }

            if (depth > generations)
            {
                break;
            }

            above.UnionWith(parents);
            // A cycle in bad data only repeats people, since the walk stops after the last generation.
            level = ties.Select(r => r.ToPersonId).Distinct().ToArray();
        }

        Guid[] parentIds = [.. above];
        Guid[] childIds = childrenOf.Values.SelectMany(c => c).Distinct().ToArray();
        List<Relationship> childParents = (await ReadQueries.ParentTiesAsync(db, childIds, ct))
            .Where(r => Lineage.Follows(r.RelationshipType)).ToList();
        Dictionary<Guid, IReadOnlyList<CoupleGroup>> couplesOf = await ReadQueries.CouplesAsync(db, parentIds, ct);

        Guid[] everyone = parentIds
            .Concat(childIds)
            .Concat(childParents.Select(r => r.FromPersonId))
            .Concat(couplesOf.Values.SelectMany(c => c).Select(c => c.OtherPersonId))
            .Distinct()
            .ToArray();
        Dictionary<Guid, TreePersonView> summaries = await people.ReadAsync(everyone, ct);

        DescendantView Build(Guid id, int depth)
        {
            if (depth == generations)
            {
                return new DescendantView(summaries[id], [], childrenBeyond.ContainsKey(id) || ThroughMatch(id, childrenBeyond).Count > 0);
            }

            // The person's own families, then those of whoever they may be.
            List<DescentFamilyView> families = FamiliesOf(id, childrenOf.GetValueOrDefault(id) ?? [], couplesOf.GetValueOrDefault(id) ?? [], depth);
            if (matches.TryGetValue(id, out FollowedMatch? match))
            {
                Guid other = match.OtherPersonId;
                PossibleMatchPersonView through = new(match.PossibleMatchId, other, summaries[other].Untrusted);
                // The couple the two form is among the person's own.
                IReadOnlyList<CoupleGroup> couples = [.. (couplesOf.GetValueOrDefault(other) ?? []).Where(c => c.OtherPersonId != id)];
                families.AddRange(FamiliesOf(other, ThroughMatch(id, childrenOf), couples, depth).Select(f => f with { ThroughMatch = through }));
            }

            return new DescendantView(summaries[id], families, false);
        }

        // The children of whoever the person may be, without the person and the children who are their own too.
        List<Guid> ThroughMatch(Guid id, Dictionary<Guid, List<Guid>> children) =>
            matches.TryGetValue(id, out FollowedMatch? match)
                ? [.. (children.GetValueOrDefault(match.OtherPersonId) ?? []).Except([id, .. children.GetValueOrDefault(id) ?? []])]
                : [];

        // The families these children and couples of a person's make, the person being the given number of generations down.
        List<DescentFamilyView> FamiliesOf(Guid id, List<Guid> unordered, IReadOnlyList<CoupleGroup> couples, int depth)
        {
            List<Guid> children = OrderChildren(unordered, summaries);
            List<DescentFamilyView> families = [];

            // Each child's other parents decide the family the child is listed in.
            Dictionary<string, (List<Guid> CoParents, List<Guid> Children)> byCoParents = [];
            foreach (Guid child in children)
            {
                List<Guid> coParents = childParents
                    .Where(r => r.ToPersonId == child && r.FromPersonId != id)
                    .Select(r => r.FromPersonId)
                    .Distinct()
                    .OrderBy(p => p)
                    .ToList();
                string key = string.Join(',', coParents);
                if (!byCoParents.TryGetValue(key, out (List<Guid> CoParents, List<Guid> Children) group))
                {
                    group = (coParents, []);
                    byCoParents[key] = group;
                }

                group.Children.Add(child);
            }

            DescentFamilyView Family(string kind, List<Guid> coParents, List<Guid> ofFamily, DescentCoupleView? couple = null) =>
                new(kind, coParents.Select(p => summaries[p]).ToList(), ofFamily.Select(c => Build(c, depth + 1)).ToList(), couple);

            // Every couple is a family, with children or without; the children shared with the other person go to the
            // latest couple the two form, so after a divorce and a remarriage the earlier couple has none.
            Dictionary<Guid, CoupleGroup> latest = couples.GroupBy(c => c.OtherPersonId).ToDictionary(g => g.Key, g => g.Last());
            foreach (CoupleGroup couple in couples)
            {
                List<Guid> shared = ReferenceEquals(latest[couple.OtherPersonId], couple)
                    && byCoParents.Remove(couple.OtherPersonId.ToString(), out (List<Guid> CoParents, List<Guid> Children) group)
                        ? group.Children
                        : [];
                families.Add(Family(CoupleFamily, [couple.OtherPersonId], shared, new DescentCoupleView(couple.Relation, couple.Marks)));
            }

            families.AddRange(byCoParents.Values
                .Where(g => g.CoParents.Count > 0)
                .Select(g => Family(CoParentsFamily, g.CoParents, g.Children)));
            families.AddRange(byCoParents.Values
                .Where(g => g.CoParents.Count == 0)
                .Select(g => Family(UnrecordedFamily, [], g.Children)));
            return families;
        }

        return projection.Project(rules, new DescendantsView(personId, Build(personId, 0)));
    }

    // Children in the order the person read lists siblings.
    private static List<Guid> OrderChildren(List<Guid> children, Dictionary<Guid, TreePersonView> summaries) =>
        [.. ReadQueries.OrderByBirth(children.Select(id => summaries[id]), p => p.Life, p => p.Untrusted.NameAsWritten, p => p.PersonId).Select(p => p.PersonId)];
}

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

    public const string MarriageFamily = "marriage";
    public const string CoParentsFamily = "coParents";
    public const string UnrecordedFamily = "unrecorded";

    public async Task<DescendantsView?> GetAsync(Actor actor, Guid personId, int generations, CancellationToken ct)
    {
        if (generations is < 1 or > MaxGenerations)
        {
            throw new WriteRejectedException("invalid_generations", $"Descendants are read 1 to {MaxGenerations} generations down.");
        }

        AudienceRules rules = await audience.ForAsync(actor, ct);
        if (rules.IsHidden(personId) || !await db.Persons.AnyAsync(p => p.Id == personId, ct))
        {
            return null;
        }

        // Walk down a generation at a time. The children of the last generation read are only looked up to say
        // whether there are any.
        Dictionary<Guid, List<Guid>> childrenOf = [];
        HashSet<Guid> withChildrenBeyond = [];
        // Everyone above the last generation read, whose families are drawn whether or not they have children.
        HashSet<Guid> above = [];
        Guid[] level = [personId];
        for (int depth = 1; depth <= generations + 1 && level.Length > 0; depth++)
        {
            if (depth <= generations)
            {
                above.UnionWith(level);
            }

            List<Relationship> ties = await ReadQueries.ChildRelationships(db, level)
                .Where(r => db.Persons.Any(p => p.Id == r.ToPersonId))
                .ToListAsync(ct);
            // A child the audience cannot follow goes with their whole line, and does not count as children beyond; a root
            // the audience cannot follow is drawn alone.
            ties = ties.Where(r => Lineage.Follows(r.RelationshipType) && !rules.Unlinked(r.ToPersonId) && !rules.Unlinked(r.FromPersonId)).ToList();
            if (depth > generations)
            {
                withChildrenBeyond.UnionWith(ties.Select(r => r.FromPersonId));
                break;
            }

            foreach (IGrouping<Guid, Relationship> ofParent in ties.GroupBy(r => r.FromPersonId))
            {
                childrenOf[ofParent.Key] = ofParent.Select(r => r.ToPersonId).Distinct().ToList();
            }

            // A cycle in bad data only repeats people, since the walk stops after the last generation.
            level = ties.Select(r => r.ToPersonId).Distinct().ToArray();
        }

        Guid[] parentIds = [.. above];
        Guid[] childIds = childrenOf.Values.SelectMany(c => c).Distinct().ToArray();
        List<Relationship> childParents = await ReadQueries.ParentRelationships(db, childIds)
            .Where(r => db.Persons.Any(p => p.Id == r.FromPersonId))
            .ToListAsync(ct);
        childParents = childParents.Where(r => Lineage.Follows(r.RelationshipType) && !rules.Unlinked(r.FromPersonId)).ToList();
        Dictionary<Guid, List<Guid>> spousesOf = await SpousesAsync(parentIds, rules, ct);

        Guid[] everyone = parentIds
            .Concat(childIds)
            .Concat(childParents.Select(r => r.FromPersonId))
            .Concat(spousesOf.Values.SelectMany(s => s))
            .Distinct()
            .ToArray();
        Dictionary<Guid, TreePersonView> summaries = await people.ReadAsync(everyone, ct);

        DescendantView Build(Guid id, int depth)
        {
            if (depth == generations)
            {
                return new DescendantView(summaries[id], [], withChildrenBeyond.Contains(id));
            }

            List<Guid> children = OrderChildren(childrenOf.GetValueOrDefault(id) ?? [], summaries);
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

            DescentFamilyView Family(string kind, List<Guid> coParents, List<Guid> ofFamily) =>
                new(kind, coParents.Select(p => summaries[p]).ToList(), ofFamily.Select(c => Build(c, depth + 1)).ToList());

            foreach (Guid spouse in spousesOf.GetValueOrDefault(id) ?? [])
            {
                string key = spouse.ToString();
                List<Guid> shared = byCoParents.Remove(key, out (List<Guid> CoParents, List<Guid> Children) group) ? group.Children : [];
                families.Add(Family(MarriageFamily, [spouse], shared));
            }

            families.AddRange(byCoParents.Values
                .Where(g => g.CoParents.Count > 0)
                .Select(g => Family(CoParentsFamily, g.CoParents, g.Children)));
            families.AddRange(byCoParents.Values
                .Where(g => g.CoParents.Count == 0)
                .Select(g => Family(UnrecordedFamily, [], g.Children)));
            return new DescendantView(summaries[id], families, false);
        }

        return projection.Project(rules, new DescendantsView(personId, Build(personId, 0)));
    }

    // Children in the order the person read lists siblings.
    private static List<Guid> OrderChildren(List<Guid> children, Dictionary<Guid, TreePersonView> summaries) =>
        [.. ReadQueries.OrderByBirth(children.Select(id => summaries[id]), p => p.Life, p => p.Untrusted.NameAsWritten, p => p.PersonId).Select(p => p.PersonId)];

    // Each person's spouses: the other participants of the person's own marriage facts, by the marriage's date with
    // the undated last, then the facts' order, each spouse once.
    private async Task<Dictionary<Guid, List<Guid>>> SpousesAsync(Guid[] personIds, AudienceRules rules, CancellationToken ct)
    {
        var own = await ReadQueries.OwnFactParticipants(db, personIds)
            .Join(db.Facts.AsNoTracking().Where(f => f.Type == Vocabulary.Marriage), p => p.FactId, f => f.Id, (p, f) => new { p.PersonId, Fact = f })
            .ToListAsync(ct);
        Guid[] factIds = own.Select(o => o.Fact.Id).Distinct().ToArray();
        var participants = await db.FactParticipants.AsNoTracking()
            .Where(p => factIds.Contains(p.FactId) && db.Persons.Any(q => q.Id == p.PersonId))
            .Select(p => new { p.FactId, p.PersonId })
            .ToListAsync(ct);
        participants = participants.Where(p => !rules.Unlinked(p.PersonId)).ToList();

        return own
            .Where(o => !rules.Unlinked(o.PersonId))
            .GroupBy(o => o.PersonId)
            .ToDictionary(
                g => g.Key,
                g => g
                    .Select(o => o.Fact)
                    .DistinctBy(f => f.Id)
                    .OrderBy(f => f.SortDate is null ? 1 : 0)
                    .ThenBy(f => f.SortDate)
                    .ThenBy(f => f.Order)
                    .ThenBy(f => f.Id)
                    .SelectMany(f => participants.Where(p => p.FactId == f.Id && p.PersonId != g.Key).Select(p => p.PersonId))
                    .Distinct()
                    .ToList());
    }
}

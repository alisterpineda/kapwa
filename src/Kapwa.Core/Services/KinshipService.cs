using Kapwa.Core.Model;
using Kapwa.Core.Reads;
using Kapwa.Core.Writes;

using Microsoft.EntityFrameworkCore;

namespace Kapwa.Core.Services;

public class KinshipService(KapwaDbContext db, IReadProjection projection, ReadAudience audience)
{
    public const int MaxConnections = 10;

    public const string PersonSide = "person";
    public const string OtherSide = "other";

    // Null when either ID leads to nobody.
    public async Task<KinshipView?> GetAsync(Actor actor, Guid personId, Guid otherPersonId, CancellationToken ct)
    {
        AudienceRules rules = await audience.ForAsync(actor, ct);
        if (await KeptAsync(personId, ct) is not Guid person || await KeptAsync(otherPersonId, ct) is not Guid other)
        {
            return null;
        }

        if (person == other)
        {
            throw new WriteRejectedException("invalid_value", "Give two different people.");
        }

        Guid[] both = [person, other];
        List<KinCouple> couples = [];
        Dictionary<(Guid PersonId, Guid PartnerId), IReadOnlyList<Guid>> factsOfCouple = [];
        foreach ((Guid self, IReadOnlyList<CoupleGroup> groups) in await ReadQueries.CouplesAsync(db, both, ct))
        {
            // The latest couple the two form says what they are to each other now.
            foreach (CoupleGroup couple in groups.GroupBy(c => c.OtherPersonId).Select(g => g.Last()))
            {
                if (rules.ShareOf([self, couple.OtherPersonId]) == FactShare.Dropped)
                {
                    continue;
                }

                couples.Add(new KinCouple(self, couple.OtherPersonId, couple.Relation, couple.Ended));
                factsOfCouple[(self, couple.OtherPersonId)] = couple.FactIds;
            }
        }

        Dictionary<Guid, Relationship> ties = await TiesAsync(both, couples, ct);
        IReadOnlyList<KinLine> lines = Kinships.Find(
            person,
            other,
            ties.Values.Select(r => new KinTie(r.Id, r.FromPersonId, r.ToPersonId, r.RelationshipType, r.Order)),
            couples);
        List<KinLine> kept = [.. lines.Take(MaxConnections)];

        List<KinStep> steps = [.. kept.SelectMany(l => l.ToPerson.Concat(l.ToOther))];
        steps.AddRange(kept.Select(l => l.Couple?.Child).OfType<KinStep>());
        Guid[] named = both
            .Concat(kept.SelectMany(l => l.AncestorIds))
            .Concat(steps.Select(s => s.PersonId))
            .Concat(steps.SelectMany(s => s.Ties).Select(t => t.ParentId))
            .Concat(kept.Where(l => l.Couple is not null).Select(l => l.Couple!.Couple.PartnerId))
            .Distinct()
            .ToArray();
        Dictionary<Guid, string?> firstNames = await ReadQueries.FirstNamesAsync(db, named, ct);
        Dictionary<Guid, string> sexes = await ReadQueries.SexesAsync(db, named, ct);
        Dictionary<Guid, (Fact? Birth, Fact? Death)> lives = await ReadQueries.PreferredLifeFactsAsync(db, named, ct);

        Guid[] relationshipIds = steps.SelectMany(s => s.Ties).Select(t => t.RelationshipId).Distinct().ToArray();
        // Any link counts, so what is cited only by a citation the reader may not see is not called unsourced.
        HashSet<Guid> citedRelationships = [.. await db.CitationLinks.AsNoTracking()
            .Where(l => l.RelationshipId != null && relationshipIds.Contains(l.RelationshipId.Value))
            .Select(l => l.RelationshipId!.Value)
            .ToListAsync(ct)];
        Guid[] factIds = factsOfCouple.Values.SelectMany(f => f).Distinct().ToArray();
        HashSet<Guid> citedFacts = [.. await db.CitationLinks.AsNoTracking()
            .Where(l => l.FactId != null && factIds.Contains(l.FactId.Value))
            .Select(l => l.FactId!.Value)
            .ToListAsync(ct)];

        KinshipStepView Step(KinStep step) => new(
            step.PersonId,
            [.. step.Ties.Select(t => new KinshipLinkView(
                t.RelationshipId, t.ParentId, t.Type, ties[t.RelationshipId].Status, !citedRelationships.Contains(t.RelationshipId)))]);

        // A co-parent couple rests on the child's links, which say what they rest on themselves.
        KinshipCoupleView Couple(KinCoupleLink link) => new(
            link.OnPersonSide ? PersonSide : OtherSide,
            link.Couple.PartnerId,
            link.Couple.Relation,
            link.Couple.Ended,
            link.Child is null && !factsOfCouple[(link.Couple.PersonId, link.Couple.PartnerId)].Any(citedFacts.Contains),
            link.Child is null ? null : Step(link.Child));

        KinshipConnectionView Connection(KinLine line) => new(
            KinWords.Of(line, sexes.GetValueOrDefault(other), line.Couple is { } link ? sexes.GetValueOrDefault(link.Couple.PartnerId) : null),
            line.AncestorIds,
            [.. line.ToPerson.Select(Step)],
            [.. line.ToOther.Select(Step)],
            line.Couple is null ? null : Couple(line.Couple));

        return projection.Project(rules, new KinshipView(
            person,
            other,
            [.. named.Select(id => ReadQueries.ViewRelated(id, firstNames, sexes, lives))],
            [.. kept.Select(Connection)],
            lines.Count - kept.Count));
    }

    // The person the ID stands for: itself, or the person kept when it was merged; null when it leads to nobody.
    private async Task<Guid?> KeptAsync(Guid personId, CancellationToken ct) =>
        await db.Persons.AnyAsync(p => p.Id == personId, ct) ? personId : await ReadQueries.MergedPersonAsync(db, personId, ct);

    // The relationships the search reads: those of the two's children, and everything above the two, their couples'
    // partners and the other parents of their children.
    private async Task<Dictionary<Guid, Relationship>> TiesAsync(Guid[] both, List<KinCouple> couples, CancellationToken ct)
    {
        List<Relationship> children = await ReadQueries.FollowedChildTiesAsync(db, both, ct);
        List<Relationship> childParents = await ReadQueries.ParentTiesAsync(db, children.Select(r => r.ToPersonId).Distinct().ToArray(), ct);
        Dictionary<Guid, Relationship> ties = childParents.ToDictionary(r => r.Id);

        Guid[] level = both
            .Concat(couples.Select(c => c.PartnerId))
            .Concat(childParents.Where(r => Lineage.Follows(r.RelationshipType)).Select(r => r.FromPersonId))
            .Distinct()
            .ToArray();
        // Each person is read once, so a loop in bad data ends.
        HashSet<Guid> seen = [.. level];
        while (level.Length > 0)
        {
            List<Relationship> parents = await ReadQueries.ParentTiesAsync(db, level, ct);
            foreach (Relationship tie in parents)
            {
                ties[tie.Id] = tie;
            }

            level = parents.Where(r => Lineage.Follows(r.RelationshipType)).Select(r => r.FromPersonId).Where(seen.Add).ToArray();
        }

        return ties;
    }
}

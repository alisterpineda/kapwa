using Kapwa.Core.Model;
using Kapwa.Core.Reads;
using Kapwa.Core.Writes;

using Microsoft.EntityFrameworkCore;

namespace Kapwa.Core.Services;

public class KinshipService(KapwaDbContext db, TreePeopleReader people, IReadProjection projection, ReadAudience audience)
{
    public const int MaxConnections = 10;

    public const string PersonSide = "person";
    public const string OtherSide = "other";

    // Null when either ID leads to nobody.
    public async Task<KinshipView?> GetAsync(Actor actor, Guid personId, Guid otherPersonId, CancellationToken ct)
    {
        AudienceRules rules = await audience.ForAsync(actor, ct);
        if (await ReadQueries.LivePersonAsync(db, personId, ct) is not Guid person
            || await ReadQueries.LivePersonAsync(db, otherPersonId, ct) is not Guid other)
        {
            return null;
        }

        if (person == other)
        {
            throw new WriteRejectedException("invalid_value", "Give two different people.");
        }

        Guid[] both = [person, other];
        Dictionary<(Guid PersonId, Guid PartnerId), RecordedCouple> recorded = await RecordedCouplesAsync(rules, both, ct);
        List<KinCouple> couples = [.. recorded.Values.Select(c => c.Couple)];

        Dictionary<Guid, Relationship> ties = await TiesAsync(both, couples, ct);
        IReadOnlyList<KinLine> lines = Kinships.Find(
            person,
            other,
            ties.Values.Select(r => new KinTie(r.Id, r.FromPersonId, r.ToPersonId, r.RelationshipType, r.Order)),
            couples);
        List<KinLine> kept = [.. lines.Take(MaxConnections)];

        List<KinStep> steps = [.. kept.SelectMany(l => l.ToPerson.Concat(l.ToOther))];
        steps.AddRange(kept.SelectMany(l => l.Couple?.Children ?? []));
        Guid[] named = both
            .Concat(kept.SelectMany(l => l.AncestorIds))
            .Concat(steps.Select(s => s.PersonId))
            .Concat(steps.SelectMany(s => s.Ties).Select(t => t.ParentId))
            .Concat(kept.Where(l => l.Couple is not null).Select(l => l.Couple!.Couple.PartnerId))
            .Distinct()
            .ToArray();
        Dictionary<Guid, TreePersonView> views = await people.ReadAsync(named, ct);
        string? Sex(Guid id) => views.GetValueOrDefault(id)?.Sex;

        // Those among everyone named, each once.
        List<RecordedCouple> among = [.. (await RecordedCouplesAsync(rules, named, ct)).Values
            .Where(c => Array.IndexOf(named, c.Couple.PersonId) < Array.IndexOf(named, c.Couple.PartnerId))];

        Guid[] relationshipIds = steps.SelectMany(s => s.Ties).Select(t => t.RelationshipId).Distinct().ToArray();
        // Any link counts, so what is cited only by a citation the reader may not see is not called unsourced.
        HashSet<Guid> citedRelationships = [.. await db.CitationLinks.AsNoTracking()
            .Where(l => l.RelationshipId != null && relationshipIds.Contains(l.RelationshipId.Value))
            .Select(l => l.RelationshipId!.Value)
            .ToListAsync(ct)];
        Guid[] factIds = recorded.Values.Concat(among).SelectMany(c => c.FactIds).Distinct().ToArray();
        HashSet<Guid> citedFacts = [.. await db.CitationLinks.AsNoTracking()
            .Where(l => l.FactId != null && factIds.Contains(l.FactId.Value))
            .Select(l => l.FactId!.Value)
            .ToListAsync(ct)];

        bool Unsourced(RecordedCouple couple) => !couple.FactIds.Any(citedFacts.Contains);

        KinshipStepView Step(KinStep step) => new(
            step.PersonId,
            [.. step.Ties.Select(t => new KinshipLinkView(
                t.RelationshipId, t.ParentId, t.Type, ties[t.RelationshipId].Status, !citedRelationships.Contains(t.RelationshipId)))]);

        // A co-parent couple rests on the children's links, which say what they rest on themselves.
        KinshipCoupleView Couple(KinCoupleLink link) => new(
            link.OnPersonSide ? PersonSide : OtherSide,
            link.Couple.PartnerId,
            link.Couple.Relation,
            link.Couple.Ended,
            link.Children.Count == 0 && Unsourced(recorded[(link.Couple.PersonId, link.Couple.PartnerId)]),
            [.. ReadQueries.OrderByBirth(
                link.Children,
                c => views.GetValueOrDefault(c.PersonId)?.Life,
                c => views.GetValueOrDefault(c.PersonId)?.Untrusted.NameAsWritten,
                c => c.PersonId).Select(Step)]);

        KinshipConnectionView Connection(KinLine line) => new(
            KinWords.Of(line, Sex(other), line.Couple is { } link ? Sex(link.Couple.PartnerId) : null),
            line.AncestorIds,
            [.. line.ToPerson.Select(Step)],
            [.. line.ToOther.Select(Step)],
            line.Couple is null ? null : Couple(line.Couple),
            KinWords.Along(line, person, other, Sex),
            line.Couple is null && line.ToPerson.Count > 0 && line.ToOther.Count > 0
                ? new KinshipSharedView(
                    KinWords.Shared(line.ToPerson.Count, line.AncestorIds.Count), KinWords.Shared(line.ToOther.Count, line.AncestorIds.Count))
                : null);

        return projection.Project(rules, new KinshipView(
            person,
            other,
            [.. named.Where(views.ContainsKey).Select(id => views[id]).Select(p => new KinshipPersonView(p.PersonId, p.Sex, p.Untrusted, p.Life, p.PhotoKey))],
            [.. kept.Select(Connection)],
            [.. among.Select(c => new KinshipPartnersView(c.Couple.PersonId, c.Couple.PartnerId, c.Couple.Relation, c.Couple.Ended, Unsourced(c)))],
            lines.Count - kept.Count));
    }

    private sealed record RecordedCouple(KinCouple Couple, IReadOnlyList<Guid> FactIds);

    // The couples each of these people forms by their facts, but those the reader may not see.
    private async Task<Dictionary<(Guid PersonId, Guid PartnerId), RecordedCouple>> RecordedCouplesAsync(AudienceRules rules, Guid[] personIds, CancellationToken ct)
    {
        Dictionary<(Guid PersonId, Guid PartnerId), RecordedCouple> couples = [];
        foreach ((Guid self, IReadOnlyList<CoupleGroup> groups) in await ReadQueries.CouplesAsync(db, personIds, ct))
        {
            // The latest couple the two form says what they are to each other now.
            foreach (CoupleGroup couple in groups.GroupBy(c => c.OtherPersonId).Select(g => g.Last()))
            {
                if (rules.ShareOf([self, couple.OtherPersonId]) != FactShare.Dropped)
                {
                    couples[(self, couple.OtherPersonId)] = new RecordedCouple(
                        new KinCouple(self, couple.OtherPersonId, couple.Relation, couple.Ended), couple.FactIds);
                }
            }
        }

        return couples;
    }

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

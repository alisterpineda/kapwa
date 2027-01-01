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
        // A match between the two says that they are one, not how they are related.
        Dictionary<Guid, FollowedMatch> followed = (await PossibleMatches.FollowedAsync(db, rules, ct))
            .Where(f => !both.Contains(f.Value.PersonId) || !both.Contains(f.Value.OtherPersonId))
            .ToDictionary();
        Guid[] bothAndOthers = PossibleMatches.WithOthers(followed, both);
        Dictionary<(Guid PersonId, Guid PartnerId), RecordedCouple> recorded = await RecordedCouplesAsync(rules, bothAndOthers, ct);
        List<KinCouple> couples = [.. recorded.Values.Select(c => c.Couple)];

        Dictionary<Guid, Relationship> ties = await TiesAsync(bothAndOthers, couples, followed, ct);
        List<KinTie> kinTies = [.. ties.Values.Select(r => new KinTie(r.Id, r.FromPersonId, r.ToPersonId, r.RelationshipType, r.Order))];
        List<KinMatchLine> lines =
        [
            .. Kinships.Find(person, other, kinTies, couples.Where(c => both.Contains(c.PersonId)))
                .Select(l => new KinMatchLine(l, [], [], l.Couple is { Children.Count: 0 } link ? link.Couple : null)),
            .. Kinships.FindThroughMatches(person, other, kinTies, couples, followed.Values),
        ];
        List<KinMatchLine> kept = [.. lines.Take(MaxConnections)];

        List<KinStep> steps = [.. StepsOn(kept)];
        Guid[] named = both.Concat(PeopleOn(kept)).Distinct().ToArray();
        List<KinshipPossibleMatchView> matches = await MatchesAsync(rules, person, other, kept, followed, ct);
        Guid[] shown = named.Concat(matches.SelectMany(m => new[] { m.PersonId, m.OtherPersonId })).Distinct().ToArray();
        Dictionary<Guid, TreePersonView> views = await people.ReadAsync(shown, ct);
        string? Sex(Guid id) => views.GetValueOrDefault(id)?.Sex;

        // Those among everyone on a connection, each once.
        List<RecordedCouple> among = [.. (await RecordedCouplesAsync(rules, named, ct)).Values
            .Where(c => Array.IndexOf(named, c.Couple.PersonId) < Array.IndexOf(named, c.Couple.PartnerId))];
        // And the couples recorded on the other person of a match, by the people their connection shows.
        foreach (KinMatchLine line in kept)
        {
            if (line is { Recorded: { } source, Line.Couple.Couple: { } couple }
                && !among.Any(c => (c.Couple.PersonId, c.Couple.PartnerId) == (couple.PersonId, couple.PartnerId)
                    || (c.Couple.PersonId, c.Couple.PartnerId) == (couple.PartnerId, couple.PersonId)))
            {
                among.Add(recorded[(source.PersonId, source.PartnerId)] with { Couple = couple });
            }
        }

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

        // The matches whose other person is recorded in place of the one shown.
        Guid[] MatchesBetween(params (Guid Recorded, Guid Shown)[] people) =>
            [.. people.Where(p => p.Recorded != p.Shown).Select(p => followed[p.Recorded].PossibleMatchId)];

        KinshipLinkView Link(KinTie tie)
        {
            Relationship relationship = ties[tie.RelationshipId];
            return new KinshipLinkView(
                tie.RelationshipId,
                tie.ParentId,
                tie.Type,
                relationship.Status,
                !citedRelationships.Contains(tie.RelationshipId),
                MatchesBetween((relationship.FromPersonId, tie.ParentId), (relationship.ToPersonId, tie.ChildId)));
        }

        KinshipStepView Step(KinStep step) => new(step.PersonId, [.. step.Ties.Select(Link)]);

        // The source is the couple as recorded. A co-parent couple has none: it rests on the children's links, which say what they rest on
        // themselves.
        KinshipCoupleView Couple(KinCoupleLink link, KinCouple? source) => new(
            link.OnPersonSide ? PersonSide : OtherSide,
            link.Couple.PartnerId,
            link.Couple.Relation,
            link.Couple.Ended,
            source is not null && Unsourced(recorded[(source.PersonId, source.PartnerId)]),
            [.. ReadQueries.OrderByBirth(
                link.Children,
                c => views.GetValueOrDefault(c.PersonId)?.Life,
                c => views.GetValueOrDefault(c.PersonId)?.Untrusted.NameAsWritten,
                c => c.PersonId).Select(Step)],
            source is null ? [] : MatchesBetween((source.PersonId, link.Couple.PersonId), (source.PartnerId, link.Couple.PartnerId)));

        KinshipConnectionView Connection(KinMatchLine matchLine)
        {
            KinLine line = matchLine.Line;
            return new KinshipConnectionView(
                KinWords.Of(line, Sex(other), line.Couple is { } link ? Sex(link.Couple.PartnerId) : null),
                line.AncestorIds,
                [.. line.ToPerson.Select(Step)],
                [.. line.ToOther.Select(Step)],
                line.Couple is null ? null : Couple(line.Couple, matchLine.Recorded),
                KinWords.Along(line, person, other, Sex),
                line.Couple is null && line.ToPerson.Count > 0 && line.ToOther.Count > 0
                    ? new KinshipSharedView(
                        KinWords.Shared(line.ToPerson.Count, line.AncestorIds.Count), KinWords.Shared(line.ToOther.Count, line.AncestorIds.Count))
                    : null,
                matchLine.PossibleMatchIds,
                matchLine.AlternativeMatchIds);
        }

        return projection.Project(rules, new KinshipView(
            person,
            other,
            [.. shown.Where(views.ContainsKey).Select(id => views[id]).Select(p => new KinshipPersonView(p.PersonId, p.Sex, p.Untrusted, p.Life, p.PhotoKey))],
            [.. kept.Select(Connection)],
            [.. among.Select(c => new KinshipPartnersView(c.Couple.PersonId, c.Couple.PartnerId, c.Couple.Relation, c.Couple.Ended, Unsourced(c)))],
            matches,
            lines.Count - kept.Count));
    }

    private static IEnumerable<KinStep> StepsOn(IReadOnlyList<KinMatchLine> lines) =>
        lines.SelectMany(l => l.Line.ToPerson.Concat(l.Line.ToOther)).Concat(lines.SelectMany(l => l.Line.Couple?.Children ?? []));

    // Everyone these lines name but the two compared, who may be left out: the ancestors, those on the steps and the couples' partners.
    private static IEnumerable<Guid> PeopleOn(IReadOnlyList<KinMatchLine> lines) =>
        lines.SelectMany(l => l.Line.AncestorIds)
            .Concat(StepsOn(lines).Select(s => s.PersonId))
            .Concat(lines.Select(l => l.Line.Couple?.Couple.PartnerId).OfType<Guid>());

    // The matches the lines kept rest on, each with the person the first of those lines shows, then an open one between the two
    // themselves, unless either is masked from the reader.
    private async Task<List<KinshipPossibleMatchView>> MatchesAsync(
        AudienceRules rules, Guid person, Guid other, List<KinMatchLine> kept, Dictionary<Guid, FollowedMatch> followed, CancellationToken ct)
    {
        ILookup<Guid, FollowedMatch> sides = followed.Values.ToLookup(m => m.PossibleMatchId);

        List<KinshipPossibleMatchView> matches =
        [
            .. kept
                .SelectMany(l =>
                {
                    HashSet<Guid> shown = [person, other, .. PeopleOn([l])];
                    return l.PossibleMatchIds.Select(id => sides[id].OrderByDescending(m => shown.Contains(m.PersonId)).First());
                })
                .DistinctBy(m => m.PossibleMatchId)
                .Select(m => new KinshipPossibleMatchView(m.PossibleMatchId, m.PersonId, m.OtherPersonId)),
        ];

        if (!rules.IsMasked(person) && !rules.IsMasked(other))
        {
            matches.AddRange((await db.PossibleMatches.AsNoTracking()
                .Where(m => m.Status == null
                    && ((m.FirstPersonId == person && m.SecondPersonId == other) || (m.FirstPersonId == other && m.SecondPersonId == person)))
                .Select(m => m.Id)
                .ToListAsync(ct))
                .Select(id => new KinshipPossibleMatchView(id, person, other)));
        }

        return matches;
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

    // The relationships the search reads: those of the children of the two and of whoever they may be, and everything above them, their
    // couples' partners and the other parents of their children. A followed match is crossed wherever one is met.
    private async Task<Dictionary<Guid, Relationship>> TiesAsync(
        Guid[] personIds, List<KinCouple> couples, Dictionary<Guid, FollowedMatch> followed, CancellationToken ct)
    {
        List<Relationship> children = await ReadQueries.FollowedChildTiesAsync(db, personIds, ct);
        Guid[] childIds = PossibleMatches.WithOthers(followed, [.. children.Select(r => r.ToPersonId)]);
        List<Relationship> childParents = await ReadQueries.ParentTiesAsync(db, childIds, ct);
        Dictionary<Guid, Relationship> ties = childParents.ToDictionary(r => r.Id);

        Guid[] level = PossibleMatches.WithOthers(
            followed,
            [
                .. personIds,
                .. couples.Select(c => c.PartnerId),
                .. childParents.Where(r => Lineage.Follows(r.RelationshipType)).Select(r => r.FromPersonId),
            ]);
        // Each person is read once, so a loop in bad data ends.
        HashSet<Guid> seen = [.. level];
        while (level.Length > 0)
        {
            List<Relationship> parents = await ReadQueries.ParentTiesAsync(db, level, ct);
            foreach (Relationship tie in parents)
            {
                ties[tie.Id] = tie;
            }

            Guid[] above = [.. parents.Where(r => Lineage.Follows(r.RelationshipType)).Select(r => r.FromPersonId)];
            level = [.. PossibleMatches.WithOthers(followed, above).Where(seen.Add)];
        }

        return ties;
    }
}

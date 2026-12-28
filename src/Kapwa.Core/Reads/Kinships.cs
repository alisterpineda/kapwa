namespace Kapwa.Core.Reads;

// A parent-child relationship as the search reads it.
public sealed record KinTie(Guid RelationshipId, Guid ParentId, Guid ChildId, string Type, int Order);

// A couple one of the two people is in: PersonId is that person and PartnerId the other. Relation is spouse, partner or co_parent.
public sealed record KinCouple(Guid PersonId, Guid PartnerId, string Relation, bool Ended);

// One generation down: the person, and their ties to the person or people one generation up on the line.
public sealed record KinStep(Guid PersonId, IReadOnlyList<KinTie> Ties);

// The couple at one end of a line. OnPersonSide says which of the two compared is in it; Children are those two co-parents share, none for others.
// HalfChildren is set when the children and the first person's side meet in the partner alone, and both have another parent recorded.
public sealed record KinCoupleLink(bool OnPersonSide, KinCouple Couple, IReadOnlyList<KinStep> Children, bool HalfChildren = false);

// One way two people are related. The steps run down from AncestorIds, to each of the two or to the partner of the one a couple joins on.
// In a direct line AncestorIds is the elder of the two alone, whose own side has no steps.
public sealed record KinLine(
    IReadOnlyList<Guid> AncestorIds, IReadOnlyList<KinStep> ToPerson, IReadOnlyList<KinStep> ToOther, bool Half, KinCoupleLink? Couple);

public static class Kinships
{
    public static IReadOnlyList<KinLine> Find(Guid personId, Guid otherId, IEnumerable<KinTie> ties, IEnumerable<KinCouple> couples)
    {
        List<KinTie> all = [.. ties];

        // Of several ties between one parent and one child only the first counts.
        List<KinTie> followed = [.. InOrder(all.Where(t => Lineage.Follows(t.Type))).DistinctBy(t => (t.ParentId, t.ChildId))];
        Graph graph = new(followed.ToLookup(t => t.ChildId), followed.ToLookup(t => t.ParentId));

        List<KinLine> plain = [.. Descent(graph, personId, otherId), .. Direct(all, personId, otherId)];
        ILookup<Guid, Guid> parentsByAnyTie = all.ToLookup(t => t.ChildId, t => t.ParentId);
        IEnumerable<KinLine> throughCouples = ThroughCouples(graph, personId, otherId, [.. couples])
            .Where(line => !Explained(line.Couple!.Couple, plain, personId, otherId, parentsByAnyTie));

        return Sorted([.. plain, .. throughCouples]);
    }

    private static IOrderedEnumerable<KinTie> InOrder(IEnumerable<KinTie> ties) =>
        ties.OrderBy(t => Rank(t.Type)).ThenBy(t => t.Order).ThenBy(t => t.RelationshipId);

    // The followed types in the walk's order, then the ones that count only between the two themselves.
    private static int Rank(string type) => Lineage.TypeRank(type) ?? type switch
    {
        Vocabulary.Step => 3,
        Vocabulary.Foster => 4,
        _ => 5,
    };

    private static List<KinLine> Sorted(IEnumerable<KinLine> lines) =>
    [
        .. lines
            .OrderBy(Length)
            .ThenBy(l => l.Couple is not null)
            .ThenBy(l => l.Half)
            .ThenBy(l => Steps(l).SelectMany(s => s.Ties).Sum(t => Rank(t.Type)))
            .ThenBy(l => l.AncestorIds[0]),
    ];

    // Co-parents are two steps apart, down to the child and up again.
    private static int Length(KinLine line) => line.ToPerson.Count + line.ToOther.Count + line.Couple switch
    {
        null => 0,
        { Children.Count: 0 } => 1,
        _ => 2,
    };

    // Of the children two co-parents share the first alone, so that having more does not count against a line.
    private static IEnumerable<KinStep> Steps(KinLine line) =>
        line.ToPerson.Concat(line.ToOther).Concat(line.Couple?.Children.Take(1) ?? []);

    // Step, foster and guardian ties, which join only a parent and their own child.
    private static IEnumerable<KinLine> Direct(List<KinTie> ties, Guid personId, Guid otherId) =>
        InOrder(ties.Where(t => !Lineage.Follows(t.Type)
                && ((t.ParentId == personId && t.ChildId == otherId) || (t.ParentId == otherId && t.ChildId == personId))))
            .DistinctBy(t => (t.ParentId, t.Type))
            .Select(t =>
            {
                List<KinStep> step = [new KinStep(t.ChildId, [t])];
                return t.ParentId == personId
                    ? new KinLine([t.ParentId], [], step, false, null)
                    : new KinLine([t.ParentId], step, [], false, null);
            });

    // The lines that leave one of the two, or arrive at the other, by a couple.
    private static IEnumerable<KinLine> ThroughCouples(Graph graph, Guid personId, Guid otherId, List<KinCouple> couples)
    {
        foreach (bool onPersonSide in new[] { true, false })
        {
            Guid self = onPersonSide ? personId : otherId;
            Guid across = onPersonSide ? otherId : personId;
            foreach ((KinCouple couple, IReadOnlyList<KinStep> children) in CouplesOf(graph, self, couples))
            {
                IEnumerable<KinLine> lines;
                if (couple.PartnerId != across)
                {
                    lines = onPersonSide ? Descent(graph, couple.PartnerId, otherId) : Descent(graph, personId, couple.PartnerId);
                }
                else
                {
                    // The couple the two are in themselves, which the first side gives.
                    lines = onPersonSide ? [new KinLine([couple.PartnerId], [], [], false, null)] : [];
                }

                foreach (KinLine line in lines)
                {
                    if (!line.AncestorIds.Contains(self) && !Steps(line).Any(s => s.PersonId == self))
                    {
                        // Down from the partner to the person's own side, and to the children: two sides that meet in the partner alone.
                        bool half = !onPersonSide && line.ToOther.Count == 0 && line.ToPerson.Count > 0 && children.Count > 0
                            && graph.ParentsOf[line.ToPerson[0].PersonId].Count() > 1;
                        yield return line with { Couple = new KinCoupleLink(onPersonSide, couple, children, half) };
                    }
                }
            }
        }
    }

    // The couples given for a person, and the other parents of their children whom no couple is given for.
    private static IEnumerable<(KinCouple Couple, IReadOnlyList<KinStep> Children)> CouplesOf(Graph graph, Guid personId, List<KinCouple> couples)
    {
        HashSet<Guid> partners = [];
        foreach (IGrouping<Guid, KinCouple> couple in couples.Where(c => c.PersonId == personId).GroupBy(c => c.PartnerId))
        {
            partners.Add(couple.Key);
            yield return (couple.Last(), []);
        }

        List<(Guid Partner, KinStep Child)> shared = [];
        foreach (Guid child in graph.ChildrenOf[personId].Select(t => t.ChildId))
        {
            foreach (Guid partner in graph.ParentsOf[child].Select(t => t.ParentId))
            {
                if (partner != personId && !partners.Contains(partner))
                {
                    shared.Add((partner, new KinStep(child, [.. graph.ParentsOf[child].Where(t => t.ParentId == personId || t.ParentId == partner)])));
                }
            }
        }

        foreach (IGrouping<Guid, KinStep> partner in shared.GroupBy(s => s.Partner, s => s.Child))
        {
            yield return (new KinCouple(personId, partner.Key, Vocabulary.CoParent, false), [.. partner]);
        }
    }

    // Whether a line without a couple already reaches a child of both, by any tie, and so says what the couple would.
    private static bool Explained(KinCouple couple, List<KinLine> plain, Guid personId, Guid otherId, ILookup<Guid, Guid> parentsByAnyTie) =>
        plain.Any(line => line.AncestorIds
            .Concat(Steps(line).Select(s => s.PersonId))
            .Append(personId)
            .Append(otherId)
            .Any(p => parentsByAnyTie[p].Contains(couple.PersonId) && parentsByAnyTie[p].Contains(couple.PartnerId)));

    // The lines of descent: each way the two go up to someone they share, or one to the other.
    private static IEnumerable<KinLine> Descent(Graph graph, Guid personId, Guid otherId)
    {
        Climb person = new(graph, personId);
        Climb other = new(graph, otherId);

        List<Meeting> meetings = [];
        foreach (Guid ancestor in person.Reached.Where(other.Has))
        {
            foreach (Guid? personChild in person.ChildrenOf(ancestor))
            {
                foreach (Guid? otherChild in other.ChildrenOf(ancestor))
                {
                    if (personChild == otherChild)
                    {
                        continue;
                    }

                    List<Guid> personSide = person.DownFrom(personChild);
                    List<Guid> otherSide = other.DownFrom(otherChild);

                    // Sides that pass the ancestor again or each other meet lower down.
                    if (!personSide.Contains(ancestor) && !otherSide.Contains(ancestor) && !personSide.Intersect(otherSide).Any())
                    {
                        meetings.Add(new Meeting(ancestor, personSide, otherSide));
                    }
                }
            }
        }

        // Two ancestors with the same child on both sides, as a couple have, make one line. A side with nobody on it is its
        // own person's, who is then the only ancestor.
        return meetings
            .GroupBy(m => (m.PersonSide.FirstOrDefault(), m.OtherSide.FirstOrDefault()))
            .Select(g => Line(graph, person, other, [.. g]));
    }

    private static KinLine Line(Graph graph, Climb person, Climb other, List<Meeting> meetings)
    {
        List<Guid> personSide = meetings[0].PersonSide;
        List<Guid> otherSide = meetings[0].OtherSide;
        HashSet<Guid> shared = [.. meetings.Select(m => m.AncestorId)];

        // In the order of the parents of the first side's topmost person.
        Guid topmost = personSide.Count > 0 ? personSide[0] : otherSide[0];
        List<Guid> ancestors = [.. graph.ParentsOf[topmost].Select(t => t.ParentId).Where(shared.Contains)];

        bool half = ancestors.Count == 1 && personSide.Count > 0 && otherSide.Count > 0
            && graph.ParentsOf[personSide[0]].Count() > 1 && graph.ParentsOf[otherSide[0]].Count() > 1;

        return new KinLine(ancestors, person.Steps(personSide, ancestors), other.Steps(otherSide, ancestors), half, null);
    }

    private sealed record Graph(ILookup<Guid, KinTie> ParentsOf, ILookup<Guid, KinTie> ChildrenOf);

    // One ancestor two sides reach, and the people on each from the ancestor's child down.
    private sealed record Meeting(Guid AncestorId, List<Guid> PersonSide, List<Guid> OtherSide);

    // Everyone above one person, each by the first and so shortest way up to them.
    private sealed class Climb
    {
        private readonly Graph graph;
        private readonly Guid start;

        // The tie from each ancestor down to the person they were first reached from.
        private readonly Dictionary<Guid, KinTie> via = [];

        public Climb(Graph graph, Guid start)
        {
            this.graph = graph;
            this.start = start;
            Reached.Add(start);

            // Breadth first; a person is visited once, so a loop ends.
            for (int next = 0; next < Reached.Count; next++)
            {
                foreach (KinTie tie in graph.ParentsOf[Reached[next]])
                {
                    if (!Has(tie.ParentId))
                    {
                        via[tie.ParentId] = tie;
                        Reached.Add(tie.ParentId);
                    }
                }
            }
        }

        // The start, then everyone above them, nearest first.
        public List<Guid> Reached { get; } = [];

        public bool Has(Guid personId) => personId == start || via.ContainsKey(personId);

        // The ancestor's children this side goes up through: none for the start, who has nobody below them.
        public IEnumerable<Guid?> ChildrenOf(Guid ancestorId) => ancestorId == start
            ? [null]
            : graph.ChildrenOf[ancestorId].Where(t => Has(t.ChildId)).Select(t => (Guid?)t.ChildId);

        public List<Guid> DownFrom(Guid? personId)
        {
            List<Guid> people = [];
            if (personId is Guid from)
            {
                people.Add(from);
                while (via.TryGetValue(people[^1], out KinTie? tie))
                {
                    people.Add(tie.ChildId);
                }
            }

            return people;
        }

        public List<KinStep> Steps(List<Guid> people, List<Guid> ancestors) =>
        [
            .. people.Select((id, i) => new KinStep(id, i == 0
                ? [.. ancestors.Select(a => graph.ParentsOf[id].First(t => t.ParentId == a))]
                : [via[people[i - 1]]])),
        ];
    }
}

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

// A line that holds only if the people of some matches are the same. It needs every one of PossibleMatchIds but those also among
// AlternativeMatchIds: of these it needs at least one, and one alone may not be enough. Recorded is the couple as recorded when one joins
// the line, since the line names each pair by one person; null for co-parents and for a line with no couple.
public sealed record KinMatchLine(KinLine Line, IReadOnlyList<Guid> PossibleMatchIds, IReadOnlyList<Guid> AlternativeMatchIds, KinCouple? Recorded);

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

    // The lines found with the two people of each match read as one, but those that hold without a match.
    public static IReadOnlyList<KinMatchLine> FindThroughMatches(
        Guid personId, Guid otherId, IEnumerable<KinTie> ties, IEnumerable<KinCouple> couples, IReadOnlyCollection<FollowedMatch> matches) =>
        matches.Count == 0 ? [] : new MatchedFamily(personId, otherId, ties, couples, matches).Lines();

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

    // The family with the two people of each match read as one, whom one of them stands in for: the one compared when the pair has one.
    private sealed class MatchedFamily
    {
        private readonly Guid personId;
        private readonly Guid otherId;

        // The pair each matched person is in.
        private readonly Dictionary<Guid, Pair> pairs = [];

        // The ties and couples as recorded, by who stands in for their people, in the order in which they count.
        private readonly ILookup<(Guid ParentId, Guid ChildId), KinTie> ties;
        private readonly ILookup<(Guid PersonId, Guid PartnerId), KinCouple> couples;

        public MatchedFamily(
            Guid personId, Guid otherId, IEnumerable<KinTie> ties, IEnumerable<KinCouple> couples, IReadOnlyCollection<FollowedMatch> matches)
        {
            this.personId = personId;
            this.otherId = otherId;
            foreach (FollowedMatch match in matches)
            {
                Guid[] people = [.. new[] { match.PersonId, match.OtherPersonId }.OrderByDescending(Compared).ThenBy(id => id)];
                pairs[people[0]] = pairs[people[1]] = new Pair(match.PossibleMatchId, people);
            }

            this.ties = InOrder(ties).ToLookup(t => (StandIn(t.ParentId), StandIn(t.ChildId)));
            this.couples = couples.Reverse().OrderByDescending(c => Compared(c.PersonId)).ToLookup(c => (StandIn(c.PersonId), StandIn(c.PartnerId)));
        }

        public IReadOnlyList<KinMatchLine> Lines()
        {
            IEnumerable<KinTie> asOne = ties
                .Where(g => g.Key.ParentId != g.Key.ChildId)
                .SelectMany(g => g.Select(t => t with { ParentId = g.Key.ParentId, ChildId = g.Key.ChildId }));

            // Turned round, since the search takes the last of several couples with one partner.
            IEnumerable<KinCouple> couplesAsOne = couples
                .Where(g => g.Key.PersonId != g.Key.PartnerId)
                .SelectMany(g => g.Reverse().Select(c => c with { PersonId = g.Key.PersonId, PartnerId = g.Key.PartnerId }));

            return [.. Find(personId, otherId, asOne, couplesAsOne).Select(Through).OfType<KinMatchLine>()];
        }

        private bool Compared(Guid id) => id == personId || id == otherId;

        private Guid StandIn(Guid id) => pairs.TryGetValue(id, out Pair? pair) ? pair.People[0] : id;

        // Who can be at a place on a line: either of a pair, but the two compared only as themselves.
        private Guid[] PeopleAt(Guid place) => !Compared(place) && pairs.TryGetValue(place, out Pair? pair) ? pair.People : [place];

        // The recorded ties that hold a tie of a line. A step, foster or guardian tie is a line of its own, which only one of its type holds.
        private IEnumerable<KinTie> RecordedFor(KinTie tie) =>
            ties[(tie.ParentId, tie.ChildId)].Where(t => Lineage.Follows(tie.Type) ? Lineage.Follows(t.Type) : t.Type == tie.Type);

        // The line with its people named, or null when it holds without a match.
        private KinMatchLine? Through(KinLine line)
        {
            // Any one of their children joins two co-parents, so the line holds in each way it does by one of them.
            List<(List<Hop> Hops, Standing Standing)> ways = [];
            foreach (KinStep? child in line.Couple?.Children.DefaultIfEmpty<KinStep?>(null) ?? [null])
            {
                List<Hop> hops = Hops(line, child);
                ways.AddRange(Standings(hops).Select(standing => (hops, standing)));
            }

            ways = Fewest(ways, w => w.Standing);
            (List<Hop> fewestHops, Standing fewest) = ways[0];
            if (fewest.AsOne.Count == 0)
            {
                return null;
            }

            List<Guid> needed = [.. ways.SelectMany(w => PlacesOn(w.Hops)).Distinct().Where(place => ways.Any(w => w.Standing.AsOne.Contains(place)))];
            List<Guid> always = [.. needed.Where(place => ways.All(w => w.Standing.AsOne.Contains(place)))];
            return Named(line, new Reading(always, needed, Names(fewestHops, fewest, needed)));
        }

        // The hops of a line from each of the two up, the first person's side first, through the one child given of two co-parents.
        private List<Hop> Hops(KinLine line, KinStep? child)
        {
            List<Hop> hops = [];

            void AddTie(KinTie tie, bool up = true)
            {
                IEnumerable<KinTie> recorded = RecordedFor(tie);
                hops.Add(up
                    ? new Hop(tie.ChildId, tie.ParentId, [.. recorded.Select(t => (t.ChildId, t.ParentId))])
                    : new Hop(tie.ParentId, tie.ChildId, [.. recorded.Select(t => (t.ParentId, t.ChildId))]));
            }

            void AddSide(bool personSide, IReadOnlyList<KinStep> steps)
            {
                if (line.Couple is { } link && link.OnPersonSide == personSide)
                {
                    (Guid self, Guid partner) = (link.Couple.PersonId, link.Couple.PartnerId);
                    if (child is null)
                    {
                        hops.Add(new Hop(self, partner, [.. couples[(self, partner)].Select(c => (c.PersonId, c.PartnerId))]));
                    }
                    else
                    {
                        AddTie(child.Ties.First(t => t.ParentId == self), up: false);
                        AddTie(child.Ties.First(t => t.ParentId == partner));
                    }
                }

                // The topmost step has a tie to each of the ancestors.
                foreach (KinTie tie in steps.Reverse().SelectMany(s => s.Ties))
                {
                    AddTie(tie);
                }
            }

            AddSide(true, line.ToPerson);
            AddSide(false, line.ToOther);
            return hops;
        }

        private IEnumerable<Guid> PlacesOn(List<Hop> hops) => hops.SelectMany(h => new[] { h.Near, h.Far }).Prepend(personId).Distinct();

        // The ways to put someone at each place so that every hop holds, with the fewest pairs that are one: none of these has all the pairs
        // that another has. A pair that is one holds a hop by either of its people.
        private List<Standing> Standings(List<Hop> hops)
        {
            Guid[] places = [.. PlacesOn(hops)];
            List<Standing> standings = [new Standing([], [])];
            for (int i = 0; i < places.Length; i++)
            {
                Guid place = places[i];
                HashSet<Guid> placed = [.. places.Take(i + 1)];
                List<Hop> joining = [.. hops.Where(h => (h.Near == place || h.Far == place) && placed.Contains(h.Near) && placed.Contains(h.Far))];
                IEnumerable<Standing> next = standings
                    .SelectMany(s => PeopleAt(place).Select(id => new Standing(new(s.People) { [place] = id }, s.AsOne))
                        .Concat(pairs.ContainsKey(place) ? [new Standing(s.People, [.. s.AsOne, place])] : []))
                    .Where(s => joining.All(h => h.Joins.Any(j => s.Holds(h.Near, j.Near) && s.Holds(h.Far, j.Far))));

                // Those alike at the places that a hop still leads on from go on alike, so of them only the fewest pairs matter.
                Guid[] open = [.. placed.Where(p => hops.Any(h => (h.Near == p && !placed.Contains(h.Far)) || (h.Far == p && !placed.Contains(h.Near))))];
                standings = [.. next
                    .GroupBy(s => string.Join(' ', open.Select(p => s.People.TryGetValue(p, out Guid id) ? id.ToString() : "either")))
                    .SelectMany(g => Fewest([.. g], s => s))];
            }

            return Fewest(standings, s => s);
        }

        // Without those that have all the pairs of another, the one with the fewest first.
        private static List<T> Fewest<T>(List<T> ways, Func<T, Standing> standingOf)
        {
            List<T> fewest = [];
            foreach (T way in ways.OrderBy(w => standingOf(w).AsOne.Count))
            {
                if (!fewest.Any(f => standingOf(f).AsOne.All(standingOf(way).AsOne.Contains)))
                {
                    fewest.Add(way);
                }
            }

            return fewest;
        }

        // Who is named at each place: whoever stands there, and of a pair that has to be one whoever holds the hop nearer the end, as the
        // one named below it where they do. The two compared are named as themselves.
        private Dictionary<Guid, Guid> Names(List<Hop> hops, Standing standing, List<Guid> needed)
        {
            Dictionary<Guid, Guid> names = new() { [personId] = personId, [otherId] = otherId };
            foreach (Hop hop in hops)
            {
                if (!names.ContainsKey(hop.Far))
                {
                    names[hop.Far] = needed.Contains(hop.Far)
                        ? hop.Joins.OrderByDescending(j => j.Near == names[hop.Near]).First().Far
                        : standing.People[hop.Far];
                }
            }

            return names;
        }

        private KinMatchLine Named(KinLine line, Reading reading)
        {
            Guid Name(Guid place) => reading.Names[place];

            // A recorded tie or couple serves when it names the people the line does, or another of a pair that has to be one.
            bool Serves(Guid place, Guid id, Guid name) => id == name || reading.Needed.Contains(place);

            KinTie? Tie(KinTie tie, Guid parent, Guid child) =>
                RecordedFor(tie)
                    .Where(t => Serves(tie.ParentId, t.ParentId, parent) && Serves(tie.ChildId, t.ChildId, child))
                    .OrderByDescending(t => (t.ParentId == parent ? 1 : 0) + (t.ChildId == child ? 1 : 0))
                    .Select(t => t with { ParentId = parent, ChildId = child })
                    .FirstOrDefault();

            KinStep Step(KinStep step)
            {
                Guid name = Name(step.PersonId);
                return new KinStep(name, [.. step.Ties.Select(t => Tie(t, Name(t.ParentId), name)!)]);
            }

            // The other children two co-parents share, where they rest on no further match.
            KinStep? Child(KinStep child)
            {
                if (reading.Names.ContainsKey(child.PersonId))
                {
                    return Step(child);
                }

                // Of a pair that has to be one, the child of the person compared comes first.
                HashSet<Guid> own = [.. RecordedFor(child.Ties.First(t => t.ParentId == line.Couple!.Couple.PersonId)).Select(t => t.ChildId)];
                foreach (Guid id in PeopleAt(child.PersonId).OrderByDescending(own.Contains))
                {
                    KinTie?[] tied = [.. child.Ties.Select(t => Tie(t, Name(t.ParentId), id))];
                    if (tied.All(t => t is not null))
                    {
                        return new KinStep(id, [.. tied.OfType<KinTie>()]);
                    }
                }

                return null;
            }

            KinCoupleLink? link = null;
            KinCouple? recorded = null;
            if (line.Couple is { } joined)
            {
                (Guid self, Guid partner) = (joined.Couple.PersonId, joined.Couple.PartnerId);
                if (joined.Children.Count == 0)
                {
                    recorded = couples[(self, partner)]
                        .Where(c => Serves(self, c.PersonId, Name(self)) && Serves(partner, c.PartnerId, Name(partner)))
                        .OrderByDescending(c => (c.PersonId == Name(self) ? 1 : 0) + (c.PartnerId == Name(partner) ? 1 : 0))
                        .First();
                }

                link = joined with
                {
                    Couple = (recorded ?? joined.Couple) with { PersonId = Name(self), PartnerId = Name(partner) },
                    Children = [.. joined.Children.Select(Child).OfType<KinStep>()],
                };
            }

            KinLine named = line with
            {
                AncestorIds = [.. line.AncestorIds.Select(Name)],
                ToPerson = [.. line.ToPerson.Select(Step)],
                ToOther = [.. line.ToOther.Select(Step)],
                Couple = link,
            };
            return new KinMatchLine(
                named,
                [.. reading.Needed.Select(place => pairs[place].PossibleMatchId)],
                [.. reading.Needed.Except(reading.Always).Select(place => pairs[place].PossibleMatchId)],
                recorded);
        }

        // The one who stands in for the two comes first.
        private sealed record Pair(Guid PossibleMatchId, Guid[] People);

        // A step between two neighbours on a line, Near the one nearer the end it is climbed from. Places are named by who stands in for
        // them, and Joins are the people that recorded ties or couples join there.
        private sealed record Hop(Guid Near, Guid Far, IReadOnlyList<(Guid Near, Guid Far)> Joins);

        // Who stands at each place but those whose pair is one.
        private sealed record Standing(Dictionary<Guid, Guid> People, List<Guid> AsOne)
        {
            public bool Holds(Guid place, Guid id) => !People.TryGetValue(place, out Guid standing) || standing == id;
        }

        // The places whose pair a line may need to be one, in the line's order, with those it always needs, and the person named at each
        // place on it. Of the needed ones that it does not always need, it needs at least one.
        private sealed record Reading(List<Guid> Always, List<Guid> Needed, Dictionary<Guid, Guid> Names);
    }
}

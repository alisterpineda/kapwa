using Kapwa.Core.Dates;
using Kapwa.Core.Issues;
using Kapwa.Core.Model;
using Kapwa.Core.Reads;

namespace Kapwa.Core.Lives;

// A fact of a person's own: its type, and the days its date can mean with the last year it writes, both null for one with no date.
public sealed record LifeFact(string Type, DateSpan? Span, int? Year)
{
    public static LifeFact Of(string type, string? date) =>
        date is not null && DateParser.TryParseSpan(date, out DateSpan span) && DateParser.TryParseWrittenDays(date, out DateSpan written)
            ? new LifeFact(type, span, written.Latest?.Year)
            : new LifeFact(type, null, null);
}

// Works out, for each person, whether a death is recorded and the latest day they can have been born. An own birth or baptism
// gives that day by itself, the latest of several. Without one it is inferred, as the earliest day that any of these allows:
// the person's own facts, their children, their parents' deaths and their parents' own limits. A person whose facts or children
// come too long after an inferred day is likely two people mixed up, so they get none and pass none on.
public static class PersonLives
{
    // The least age at which someone marries or has a child.
    public const int LeastAdultAge = 12;

    // The most years after their birth that a mother, and anyone else, has a child.
    public const int MotherYears = 60;
    public const int ParentYears = 90;

    // The most years after the inferred day that the person's couple facts and children's births, their other facts and their
    // death can come before the two are taken to conflict.
    public const int CoupleOrChildYears = 60;
    public const int FactYears = 90;
    public const int DeathYears = 110;

    // The latest day a person can have been born, and what it rests on.
    private sealed record Limit(DateOnly Day, string Reason, int? Year);

    // The ties are those of parents by birth, without any in doubt.
    public static List<PersonLife> Derive(
        IReadOnlyDictionary<Guid, string> sexes, ILookup<Guid, LifeFact> factsOf, IEnumerable<ParentTie> birthTies)
    {
        ParentTie[] ties =
        [
            .. birthTies
                .Where(t => t.ParentId != t.ChildId && sexes.ContainsKey(t.ParentId) && sexes.ContainsKey(t.ChildId))
                .DistinctBy(t => (t.ParentId, t.ChildId)),
        ];
        ILookup<Guid, Guid> childrenOf = ties.ToLookup(t => t.ParentId, t => t.ChildId);
        ILookup<Guid, Guid> parentsOf = ties.ToLookup(t => t.ChildId, t => t.ParentId);
        Dictionary<Guid, Limit> born = [];
        foreach (Guid person in sexes.Keys)
        {
            if (OwnBirth(factsOf[person]) is { } own)
            {
                born[person] = own;
            }
        }

        // Nobody in a loop of parents has an order to work in, and one of its ties is wrong, so nothing is inferred for them.
        HashSet<Guid> looped = [.. ParentLoops.Find(ties).SelectMany(l => l.PersonIds)];
        List<Guid> childrenFirst = ChildrenFirst(sexes.Keys, childrenOf, parentsOf, looped);
        Dictionary<Guid, Limit> limits;
        HashSet<Guid> conflicts = [];

        // A conflict found on the way down comes after the person's limit went up to their parents, so it is all worked out again
        // without the people in conflict, until no more are found.
        int known;
        do
        {
            known = conflicts.Count;
            limits = new(born);
            Infer();
        }
        while (conflicts.Count > known);

        return [.. sexes.Keys.Select(person => LifeOf(person, factsOf[person], limits.GetValueOrDefault(person), conflicts.Contains(person)))];

        // Up the generations, then down them, once each. A parent's limit reaches a child only on the way down, so that no limit
        // comes back to the person it began with.
        void Infer()
        {
            foreach (Guid person in childrenFirst.Where(p => !born.ContainsKey(p) && !conflicts.Contains(p)))
            {
                Settle(person,
                [
                    .. factsOf[person].Select(FromFact),
                    .. childrenOf[person].Select(c => limits.GetValueOrDefault(c) is { } child
                        ? new Limit(DateParser.AddYears(child.Day, -LeastAdultAge), LifeStatus.Child, YearOf(c, child))
                        : null),
                    .. parentsOf[person].Select(p => FromParentDeath(factsOf[p], sexes[p])),
                ]);
            }

            foreach (Guid person in Enumerable.Reverse(childrenFirst).Where(p => !born.ContainsKey(p) && !conflicts.Contains(p)))
            {
                Settle(person,
                [
                    limits.GetValueOrDefault(person),
                    .. parentsOf[person].Select(p => limits.GetValueOrDefault(p) is { } parent
                        ? new Limit(
                            DateParser.AddYears(parent.Day, sexes[p] == Vocabulary.Female ? MotherYears : ParentYears),
                            LifeStatus.Parent,
                            YearOf(p, parent))
                        : null),
                ]);
            }
        }

        // The year to name a relative's birth by: the one written, or the last it can have been when it was inferred.
        int? YearOf(Guid relative, Limit limit) => born.ContainsKey(relative) ? limit.Year : limit.Day.Year;

        // Gives the person the earliest of the limits, or none when their life goes on too long after it.
        void Settle(Guid person, IEnumerable<Limit?> found)
        {
            if (found.OfType<Limit>().MinBy(l => l.Day) is not { } earliest)
            {
                return;
            }

            if (Conflicts(earliest.Day, factsOf[person], childrenOf[person].SelectMany(c => factsOf[c].Where(IsBirth))))
            {
                conflicts.Add(person);
                limits.Remove(person);
            }
            else
            {
                limits[person] = earliest;
            }
        }
    }

    // The last day a child can be born to a parent who died by the day given: that day for a mother, a year later otherwise.
    internal static DateOnly LastBirthDay(DateOnly death, string parentSex) =>
        parentSex == Vocabulary.Female ? death : DateParser.AddYears(death, 1);

    private static bool IsBirth(LifeFact fact) => LifeStatus.OwnBirthTypes.Contains(fact.Type);

    private static bool IsCouple(LifeFact fact) => Vocabulary.CoupleFactTypes.Contains(fact.Type);

    // The latest day of the person's births and baptisms; a birth wins a tie with a baptism.
    private static Limit? OwnBirth(IEnumerable<LifeFact> facts) =>
        facts
            .Where(f => IsBirth(f) && f.Span?.Latest is not null)
            .OrderByDescending(f => f.Span!.Value.Latest)
            .ThenByDescending(f => f.Type == Vocabulary.Birth)
            .Select(f => new Limit(f.Span!.Value.Latest!.Value, f.Type, f.Year))
            .FirstOrDefault();

    // A person was born by the day of any fact of theirs, and years before one that takes an adult.
    private static Limit? FromFact(LifeFact fact) =>
        fact.Span?.Latest is { } latest
            ? new Limit(IsCouple(fact) ? DateParser.AddYears(latest, -LeastAdultAge) : latest, LifeStatus.OwnFact, fact.Year)
            : null;

    // A child is born by the mother's death, or within the year after any other parent's.
    private static Limit? FromParentDeath(IEnumerable<LifeFact> parentFacts, string parentSex) =>
        LatestDeath(parentFacts) is { Span.Latest: { } died } death
            ? new Limit(LastBirthDay(died, parentSex), LifeStatus.ParentDeath, death.Year)
            : null;

    // The death whose last day is latest, or with none that has one, the burial.
    private static LifeFact? LatestDeath(IEnumerable<LifeFact> facts)
    {
        ILookup<string, LifeFact> ended = facts.Where(f => f.Span?.Latest is not null).ToLookup(f => f.Type);
        return new[] { ended[Vocabulary.Death], ended[Vocabulary.Burial] }
            .Select(f => f.MaxBy(d => d.Span!.Value.Latest))
            .FirstOrDefault(d => d is not null);
    }

    private static bool Conflicts(DateOnly bornBy, IEnumerable<LifeFact> facts, IEnumerable<LifeFact> childrensBirths)
    {
        return facts.Any(f => IsPast(f, YearsAllowed(f))) || childrensBirths.Any(f => IsPast(f, CoupleOrChildYears));

        bool IsPast(LifeFact fact, int? years) =>
            years is { } allowed && fact.Span?.Earliest is { } earliest && earliest > DateParser.AddYears(bornBy, allowed);
    }

    // A birth or baptism is here only when it has no last day, as "after 1950", and then the person was not born before it. A
    // burial can be moved long after a death, so it says nothing.
    private static int? YearsAllowed(LifeFact fact) => fact.Type switch
    {
        Vocabulary.Birth or Vocabulary.Baptism => 0,
        Vocabulary.Death => DeathYears,
        Vocabulary.Burial => null,
        _ => IsCouple(fact) ? CoupleOrChildYears : FactYears,
    };

    private static PersonLife LifeOf(Guid personId, IEnumerable<LifeFact> facts, Limit? limit, bool conflicts)
    {
        HashSet<string> types = [.. facts.Select(f => f.Type)];
        return new PersonLife
        {
            PersonId = personId,
            DeathReason = types.Contains(Vocabulary.Death) ? Vocabulary.Death : types.Contains(Vocabulary.Burial) ? Vocabulary.Burial : null,
            DiedBy = LatestDeath(facts)?.Span?.Latest,
            BornBy = limit?.Day,
            BornByReason = conflicts ? LifeStatus.Conflict : limit?.Reason,
            BornByYear = limit?.Year,
        };
    }

    // Everyone but those in a loop, each after all their children.
    private static List<Guid> ChildrenFirst(
        IEnumerable<Guid> people, ILookup<Guid, Guid> childrenOf, ILookup<Guid, Guid> parentsOf, HashSet<Guid> looped)
    {
        Dictionary<Guid, int> waiting = people
            .Where(p => !looped.Contains(p))
            .ToDictionary(p => p, p => childrenOf[p].Count(c => !looped.Contains(c)));
        List<Guid> order = [.. waiting.Where(w => w.Value == 0).Select(w => w.Key)];
        for (int i = 0; i < order.Count; i++)
        {
            foreach (Guid parent in parentsOf[order[i]].Where(p => !looped.Contains(p)))
            {
                if (--waiting[parent] == 0)
                {
                    order.Add(parent);
                }
            }
        }

        return order;
    }
}

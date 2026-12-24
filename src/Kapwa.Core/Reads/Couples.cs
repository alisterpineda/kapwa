namespace Kapwa.Core.Reads;

// A fact of a person's that may begin or end a couple: its type, value and date, and the other people on it.
public sealed record CoupleFact(Guid FactId, string Type, string? Value, DateView? Date, int Order, IReadOnlyList<Guid> OtherPersonIds);

// A couple worked out from a person's facts: the other person, spouse or partner, the marks in date order and the facts behind them.
public sealed record CoupleGroup(Guid OtherPersonId, string Relation, IReadOnlyList<CoupleMarkView> Marks, IReadOnlyList<Guid> FactIds)
{
    public bool Ended => Marks.Any(m => Couples.Ends(m.Type));
}

// A person's couples are worked out when a page is read, never stored. Every fact of a type that begins or ends a couple folds,
// with the same other person, into one couple until a divorce or an annulment; a later beginning then starts a new couple.
// A separation ends nothing here. An undated fact sits in the earliest couple of its pair.
public static class Couples
{
    public static bool Ends(string factType) => factType is Vocabulary.Divorce or Vocabulary.Annulment;

    // A fact of the person's as Of reads it: the other people are its participants in any role but parent, less the person.
    public static CoupleFact FactOf(
        Guid personId, Guid factId, string type, string? value, DateView? date, int order, IEnumerable<(Guid PersonId, string Role)> participants) =>
        new(factId, type, value, date, order, [.. participants.Where(p => p.PersonId != personId && p.Role != Vocabulary.Parent).Select(p => p.PersonId).Distinct()]);

    public static IReadOnlyList<CoupleGroup> Of(Guid personId, IEnumerable<CoupleFact> facts)
    {
        List<(CoupleGroup Group, DateOnly? First)> couples = [];
        IEnumerable<(Guid Other, CoupleFact Fact, FactTypeDefinition Definition)> rows = facts
            .Select(f => (Fact: f, Definition: Vocabulary.FactTypeDefinitionOf(f.Type)))
            .Where(x => x.Definition is { Couple: not Vocabulary.CoupleNone })
            .SelectMany(x => x.Fact.OtherPersonIds.Where(id => id != personId).Distinct().Select(other => (other, x.Fact, x.Definition!)));

        foreach (IGrouping<Guid, (Guid Other, CoupleFact Fact, FactTypeDefinition Definition)> pair in rows.GroupBy(r => r.Other))
        {
            List<List<(CoupleFact Fact, FactTypeDefinition Definition)>> folded = [];
            List<(CoupleFact Fact, FactTypeDefinition Definition)>? current = null;
            bool ended = false;
            foreach ((_, CoupleFact fact, FactTypeDefinition definition) in pair
                .Where(r => r.Fact.Date is not null)
                .OrderBy(r => r.Fact.Date!.SortDate)
                .ThenBy(r => r.Fact.Order)
                .ThenBy(r => r.Fact.FactId))
            {
                if (current is null || (ended && definition.Couple == Vocabulary.CoupleBegins))
                {
                    current = [];
                    folded.Add(current);
                    ended = false;
                }

                current.Add((fact, definition));
                ended |= Ends(fact.Type);
            }

            foreach ((_, CoupleFact fact, FactTypeDefinition definition) in pair
                .Where(r => r.Fact.Date is null)
                .OrderBy(r => r.Fact.Order)
                .ThenBy(r => r.Fact.FactId))
            {
                if (folded.Count == 0)
                {
                    folded.Add([]);
                }

                folded[0].Add((fact, definition));
            }

            foreach (List<(CoupleFact Fact, FactTypeDefinition Definition)> couple in folded)
            {
                string relation = couple.Any(c => c.Definition.Role == Vocabulary.Spouse) ? Vocabulary.Spouse : Vocabulary.Partner;
                CoupleGroup group = new(
                    pair.Key,
                    relation,
                    [.. couple.Select(c => new CoupleMarkView(c.Fact.FactId, c.Fact.Type, c.Fact.Date, new UntrustedMarkText(c.Fact.Value)))],
                    [.. couple.Select(c => c.Fact.FactId)]);
                couples.Add((group, couple[0].Fact.Date?.SortDate));
            }
        }

        return [.. couples
            .OrderBy(c => c.First is null)
            .ThenBy(c => c.First)
            .ThenBy(c => c.Group.OtherPersonId)
            .Select(c => c.Group)];
    }
}

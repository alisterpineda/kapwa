using Kapwa.Core.Services;

namespace Kapwa.Core.Issues;

// A citation as it is compared with others: where in its source it sits, the links of its copies and the names it writes.
public sealed record LoadedCitation(Guid Id, string? Locator, IReadOnlyCollection<string> Links, IReadOnlyCollection<string> Names);

// Finds the citations that look like one record loaded twice. Two of them share a link, which names no more than a page, and
// either each has names and all those of one are on the other, or they have the same place in the source and share a name or
// one has none. Names and places are compared ignoring case and accents, and a blank one counts as none.
public static class LoadedTwice
{
    private sealed record Compared(Guid Id, string Place, HashSet<string> Names);

    // Each pair once, the lower ID first. Candidates are looked up by place and by name within each link, so that the many
    // records of one page are not all compared with each other.
    public static IReadOnlyList<(Guid First, Guid Second)> Find(IEnumerable<LoadedCitation> citations)
    {
        Dictionary<string, List<Compared>> atLink = [];
        foreach (LoadedCitation citation in citations)
        {
            Compared compared = new(citation.Id, ComparedPlace(citation.Locator), [.. ComparedNames(citation.Names)]);
            foreach (string link in citation.Links.Select(CitationHoldingOperations.LinkKey).Where(l => l.Length > 0).Distinct())
            {
                if (!atLink.TryGetValue(link, out List<Compared>? held))
                {
                    atLink[link] = held = [];
                }

                held.Add(compared);
            }
        }

        HashSet<(Guid First, Guid Second)> pairs = [];
        void Pair(Compared one, Compared other)
        {
            if (one.Id != other.Id)
            {
                pairs.Add(one.Id.CompareTo(other.Id) < 0 ? (one.Id, other.Id) : (other.Id, one.Id));
            }
        }

        foreach (List<Compared> held in atLink.Values.Where(h => h.Count > 1))
        {
            // All the names of one on the other: any such other writes the one's rarest name.
            ILookup<string, Compared> byName = held.SelectMany(c => c.Names, (c, name) => (Name: name, Citation: c))
                .ToLookup(x => x.Name, x => x.Citation);
            foreach (Compared one in held.Where(c => c.Names.Count > 0))
            {
                string rarest = one.Names.MinBy(name => byName[name].Count())!;
                foreach (Compared other in byName[rarest].Where(o => one.Names.IsSubsetOf(o.Names)))
                {
                    Pair(one, other);
                }
            }

            // The same place in the source, and a name shared or none on one of them.
            foreach (IGrouping<string, Compared> place in held.Where(c => c.Place.Length > 0).GroupBy(c => c.Place))
            {
                ILookup<string, Compared> here = place.SelectMany(c => c.Names, (c, name) => (Name: name, Citation: c))
                    .ToLookup(x => x.Name, x => x.Citation);
                foreach (Compared one in place)
                {
                    IEnumerable<Compared> others = one.Names.Count == 0 ? place : one.Names.SelectMany(name => here[name]);
                    foreach (Compared other in others)
                    {
                        Pair(one, other);
                    }
                }
            }
        }

        return [.. pairs];
    }

    // The place in the source as it is compared, empty when there is none.
    internal static string ComparedPlace(string? locator) => TextNormalizer.Normalize(locator ?? "");

    // The names as they are compared, each once and in order.
    internal static IEnumerable<string> ComparedNames(IEnumerable<string> names) =>
        names.Select(TextNormalizer.Normalize).Where(n => n.Length > 0).Distinct().Order(StringComparer.Ordinal);
}

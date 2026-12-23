using Kapwa.Core.Issues;

using Xunit;

namespace Kapwa.Tests.Unit;

public class LoadedTwiceTests
{
    [Fact]
    public void Finds_a_repeat_by_its_names_or_by_its_place_and_one_name()
    {
        // All the names of one are on the other, at another place and under a link with spaces around it.
        LoadedCitation[] byNames =
        [
            Citation("no. 4", "names", "José Cruz", "Ana"),
            Citation("no. 9", " names ", "JOSE CRUZ", "Ana", "Luis"),
        ];

        // The same place, sharing one name of two.
        LoadedCitation[] byPlace = [Citation("F. 23v", "place", "Ana", "Luis"), Citation("f. 23v", "place", "Ana", "Rosa")];

        // The same place, and one has no names.
        LoadedCitation[] nameless = [Citation("f. 8", "nameless", "Pedro"), Citation("f. 8", "nameless")];

        Assert.Equal(
            Pairs(byNames, byPlace, nameless),
            LoadedTwice.Find([.. byNames, .. byPlace, .. nameless]).Order());

        // Loaded three times, each pair that matches is listed, once however many links and names it shares.
        LoadedCitation[] thrice =
        [
            new(Guid.NewGuid(), "p. 1", ["a", "b"], ["Ana", "Luis"]),
            new(Guid.NewGuid(), "p. 1", ["a", "b"], ["Ana", "Luis"]),
            new(Guid.NewGuid(), "p. 1", ["b"], ["Ana", "Luis"]),
        ];
        Assert.Equal(
            Pairs([thrice[0], thrice[1]], [thrice[0], thrice[2]], [thrice[1], thrice[2]]),
            LoadedTwice.Find(thrice).Order());
    }

    [Fact]
    public void Leaves_out_records_that_only_share_a_page()
    {
        LoadedCitation[] citations =
        [
            // Two siblings, with the same parents.
            Citation("no. 1", "siblings", "Maria", "Jose", "Ana"),
            Citation("no. 2", "siblings", "Maria", "Jose", "Luis"),

            // Nothing shared but the link.
            Citation("no. 3", "link", "Carlos"),
            Citation("no. 4", "link", "Dolores"),

            // No place, and one name of two shared.
            Citation(null, "no place", "Elena", "Felix"),
            Citation("  ", "no place", "Elena", "Gloria"),

            // One with no names, at another place.
            Citation("no. 5", "other place", "Hector"),
            Citation("no. 6", "other place"),

            // Neither has names or a place, and a blank name is none.
            Citation(null, "nameless"),
            Citation("", "nameless", " "),

            // Alike, but at different links.
            Citation("no. 7", "one link", "Ines"),
            Citation("no. 7", "another link", "Ines"),

            // Alike, but with only a blank link.
            Citation("no. 8", " ", "Juan"),
            Citation("no. 8", " ", "Juan"),
        ];

        Assert.Empty(LoadedTwice.Find(citations));
    }

    private static LoadedCitation Citation(string? locator, string link, params string[] names) => new(Guid.NewGuid(), locator, [link], names);

    // Each pair with its lower ID first, in order.
    private static IEnumerable<(Guid First, Guid Second)> Pairs(params LoadedCitation[][] pairs) =>
        pairs
            .Select(p => p.Select(c => c.Id).Order().ToArray())
            .Select(ids => (First: ids[0], Second: ids[1]))
            .Order();
}

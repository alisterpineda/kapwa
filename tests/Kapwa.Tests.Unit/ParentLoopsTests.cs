using Kapwa.Core.Issues;

using Xunit;

namespace Kapwa.Tests.Unit;

public class ParentLoopsTests
{
    [Fact]
    public void Finds_each_loop_once_whatever_its_length()
    {
        // Two people who are each other's parent, one of them recorded twice as the other's.
        Guid[] pair = People(2);
        ParentTie[] pairTies = [Tie(pair[0], pair[1]), Tie(pair[0], pair[1]), Tie(pair[1], pair[0])];

        // A ring of four, with a parent of one of them and a child of another hanging off it.
        Guid[] ring = People(4);
        ParentTie[] ringTies = [.. ring.Select((id, i) => Tie(id, ring[(i + 1) % ring.Length]))];
        Guid[] hanging = People(2);

        // A family with no loop: two parents, their child, and that child's child, who is also a grandparent's by another tie.
        Guid[] family = People(4);
        ParentTie[] familyTies =
        [
            Tie(family[0], family[2]), Tie(family[1], family[2]), Tie(family[2], family[3]), Tie(family[0], family[3]),
        ];

        Guid[] line = People(100_000);
        ParentTie[] lineTies = [.. line.Select((id, i) => Tie(id, line[(i + 1) % line.Length]))];

        IReadOnlyList<ParentLoop> loops = ParentLoops.Find(
            [.. pairTies, .. ringTies, Tie(hanging[0], ring[0]), Tie(ring[2], hanging[1]), .. familyTies, .. lineTies]);

        (Guid[] People, ParentTie[] Ties)[] expected = [(pair, pairTies), (ring, ringTies), (line, lineTies)];
        Assert.Equal(expected.Length, loops.Count);
        foreach ((Guid[] people, ParentTie[] ties) in expected)
        {
            Guid first = people.Order().First();
            ParentLoop loop = Assert.Single(loops, l => l.PersonIds[0] == first);
            Assert.Equal(people.Order(), loop.PersonIds);
            Assert.Equal(ties.Select(t => t.RelationshipId).Order(), loop.RelationshipIds);
        }
    }

    private static Guid[] People(int count) => [.. Enumerable.Range(0, count).Select(_ => Guid.NewGuid())];

    private static ParentTie Tie(Guid parent, Guid child) => new(Guid.NewGuid(), parent, child);
}

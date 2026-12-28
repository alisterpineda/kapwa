using Kapwa.Core;
using Kapwa.Core.Reads;

using Xunit;

namespace Kapwa.Tests.Unit;

public class KinshipsTests
{
    private static readonly Guid P = Id(1);
    private static readonly Guid Q = Id(2);
    private static readonly Guid Q1 = Id(3);
    private static readonly Guid C1 = Id(4);
    private static readonly Guid C2 = Id(5);
    private static readonly Guid F = Id(6);
    private static readonly Guid M = Id(7);
    private static readonly Guid Z = Id(8);
    private static readonly Guid G = Id(9);
    private static readonly Guid H = Id(10);
    private static readonly Guid W = Id(11);
    private static readonly Guid V = Id(12);
    private static readonly Guid U = Id(13);
    private static readonly Guid T = Id(14);
    private static readonly Guid X = Id(15);
    private static readonly Guid S = Id(16);
    private static readonly Guid SF = Id(17);
    private static readonly Guid SS = Id(18);
    private static readonly Guid R = Id(19);

    [Fact]
    public void Finds_each_line_two_people_meet_on_and_the_closest_first()
    {
        List<KinTie> family =
        [
            Tie(F, C1), Tie(M, C1, order: 1), Tie(F, C2), Tie(M, C2, order: 1),
            Tie(C1, P), Tie(C2, Q1), Tie(Q1, Q),
        ];

        KinLine cousins = Assert.Single(Find(P, Q, family));
        Assert.Equal([F, M], cousins.AncestorIds);
        Assert.Equal([C1, P], People(cousins.ToPerson));
        Assert.Equal([C2, Q1, Q], People(cousins.ToOther));
        Assert.Equal([F, M], cousins.ToPerson[0].Ties.Select(t => t.ParentId));
        Assert.Equal([F, M], cousins.ToOther[0].Ties.Select(t => t.ParentId));
        Assert.False(cousins.Half);

        KinLine direct = Assert.Single(Find(F, Q, family));
        Assert.Equal([F], direct.AncestorIds);
        Assert.Empty(direct.ToPerson);
        Assert.Equal([C2, Q1, Q], People(direct.ToOther));

        IReadOnlyList<KinLine> further = Find(P, Q, [.. family, Tie(Z, F), Tie(Z, M)]);
        Assert.Equal(3, further.Count);
        Assert.Equal([F, M], further[0].AncestorIds);
        Assert.All(further.Skip(1), line =>
        {
            Assert.Equal([Z], line.AncestorIds);
            Assert.Equal(3, line.ToPerson.Count);
            Assert.Equal(4, line.ToOther.Count);
        });
        Assert.Equal([F, M], further.Skip(1).Select(l => l.ToPerson[0].PersonId).Order());

        IReadOnlyList<KinLine> both = Find(P, Q,
        [
            .. family,
            Tie(W, P, order: 1), Tie(V, Q, order: 1), Tie(U, V), Tie(T, U), Tie(G, W), Tie(H, W, order: 1), Tie(G, T), Tie(H, T, order: 1),
        ]);
        Assert.Equal(2, both.Count);
        Assert.Equal([F, M], both[0].AncestorIds);
        Assert.Equal([G, H], both[1].AncestorIds);
        Assert.Equal([W, P], People(both[1].ToPerson));
        Assert.Equal([T, U, V, Q], People(both[1].ToOther));
    }

    [Fact]
    public void Gives_each_way_down_from_one_of_the_two_and_the_shortest_first()
    {
        // F is Q's great-grandparent through C1, whom their ties name first, and grandparent through C2.
        List<KinTie> family = [Tie(F, C1), Tie(F, C2, order: 1), Tie(C1, Q1), Tie(Q1, Q), Tie(C2, Q, order: 1)];

        Assert.Equal([2, 3], Find(Q, F, family).Select(l => l.ToPerson.Count));
        Assert.Equal([2, 3], Find(F, Q, family).Select(l => l.ToOther.Count));
        Assert.Equal([2, 3], Find(S, Q, family, Spouses(S, F)).Select(l => l.ToOther.Count));

        // A grandparent who adopted their grandchild.
        List<KinTie> adopted = [Tie(F, C1), Tie(C1, P), Tie(F, P, Vocabulary.Adopted)];

        IReadOnlyList<KinLine> up = Find(P, F, adopted);
        Assert.Equal(2, up.Count);
        Assert.Equal(Vocabulary.Adopted, Assert.Single(Assert.Single(up[0].ToPerson).Ties).Type);
        Assert.Equal([C1, P], People(up[1].ToPerson));
        Assert.Equal([1, 2], Find(F, P, adopted).Select(l => l.ToOther.Count));
    }

    [Fact]
    public void Says_half_only_when_both_have_another_parent()
    {
        KinLine differing = Assert.Single(Find(C1, C2, [Tie(F, C1), Tie(F, C2), Tie(M, C1), Tie(Z, C2)]));
        Assert.True(differing.Half);

        KinLine unrecorded = Assert.Single(Find(C1, C2, [Tie(F, C1), Tie(F, C2), Tie(M, C1)]));
        Assert.False(unrecorded.Half);

        KinLine full = Assert.Single(Find(C1, C2, [Tie(F, C1), Tie(F, C2), Tie(M, C1), Tie(M, C2)]));
        Assert.False(full.Half);
        Assert.Equal(2, full.AncestorIds.Count);
    }

    [Fact]
    public void Ends_on_a_loop_and_never_follows_a_step_parent()
    {
        Assert.Empty(Find(P, X, [Tie(C1, P), Tie(C2, C1), Tie(C1, C2), Tie(X, C1, Vocabulary.Step)]));
    }

    [Fact]
    public void Uses_one_tie_for_each_parent()
    {
        KinLine line = Assert.Single(Find(P, F, [Tie(F, P, Vocabulary.Adopted), Tie(F, P, order: 1)]));

        Assert.Equal([F], line.AncestorIds);
        KinTie tie = Assert.Single(Assert.Single(line.ToPerson).Ties);
        Assert.Equal(Vocabulary.Birth, tie.Type);
    }

    [Fact]
    public void Joins_two_people_through_one_couple_at_either_end()
    {
        // C1 is P's parent, F a grandparent, U a great-uncle married to T. P is married to S, whose sister SS is married to R.
        List<KinTie> family = [Tie(C1, P), Tie(F, C1), Tie(Z, F), Tie(Z, U), Tie(SF, S), Tie(SF, SS)];
        KinCouple[] couples = [Spouses(P, S), Spouses(S, P), Spouses(T, U), Spouses(R, SS)];

        KinLine uncles = Assert.Single(Find(P, T, family, couples));
        Assert.False(uncles.Couple!.OnPersonSide);
        Assert.Equal(U, uncles.Couple.Couple.PartnerId);
        Assert.Empty(uncles.Couple.Children);
        Assert.Equal([Z], uncles.AncestorIds);
        Assert.Equal([U], People(uncles.ToOther));

        KinLine fathers = Assert.Single(Find(P, SF, family, couples));
        Assert.True(fathers.Couple!.OnPersonSide);
        Assert.Equal(S, fathers.Couple.Couple.PartnerId);
        Assert.Equal([S], People(fathers.ToPerson));
        Assert.Empty(fathers.ToOther);

        KinLine spouses = Assert.Single(Find(P, S, family, couples));
        Assert.Equal(S, spouses.Couple!.Couple.PartnerId);
        Assert.Empty(spouses.ToPerson);
        Assert.Empty(spouses.ToOther);

        Assert.Empty(Find(P, R, family, couples));
    }

    [Fact]
    public void Leaves_out_a_couple_that_another_line_explains()
    {
        List<KinTie> parents = [Tie(F, P), Tie(M, P, order: 1)];

        KinLine mother = Assert.Single(Find(P, M, parents, Spouses(F, M), Spouses(M, F)));
        Assert.Null(mother.Couple);

        KinCouple[] remarried = [Spouses(X, M), Spouses(M, X)];
        KinLine step = Assert.Single(Find(P, X, [.. parents, Tie(X, P, Vocabulary.Step)], remarried));
        Assert.Null(step.Couple);
        Assert.Equal(Vocabulary.Step, Assert.Single(Assert.Single(step.ToPerson).Ties).Type);

        KinLine wed = Assert.Single(Find(P, X, parents, remarried));
        Assert.Equal(M, wed.Couple!.Couple.PartnerId);
    }

    [Fact]
    public void Links_two_parents_through_their_child()
    {
        List<KinTie> parents = [Tie(F, P), Tie(M, P, order: 1)];

        KinLine unwed = Assert.Single(Find(F, M, parents));
        Assert.Equal(Vocabulary.CoParent, unwed.Couple!.Couple.Relation);
        KinStep child = Assert.Single(unwed.Couple.Children);
        Assert.Equal(P, child.PersonId);
        Assert.Equal([F, M], child.Ties.Select(t => t.ParentId));

        // Q is a child of both too, and X of the father alone.
        KinLine two = Assert.Single(Find(F, M, [.. parents, Tie(F, Q, order: 1), Tie(M, Q), Tie(F, X, order: 2)]));
        Assert.Equal([P, Q], People(two.Couple!.Children));

        KinLine wed = Assert.Single(Find(F, M, parents, Spouses(F, M), Spouses(M, F)));
        Assert.Equal(Vocabulary.Spouse, wed.Couple!.Couple.Relation);
        Assert.Empty(wed.Couple.Children);
    }

    [Fact]
    public void Puts_the_nearer_kind_of_parent_first()
    {
        IReadOnlyList<KinLine> lines = Find(
            P, X, [Tie(X, P, Vocabulary.Guardian), Tie(X, P, Vocabulary.Foster), Tie(X, P, Vocabulary.Adopted)]);

        Assert.Equal(
            [Vocabulary.Adopted, Vocabulary.Foster, Vocabulary.Guardian],
            lines.Select(l => Assert.Single(Assert.Single(l.ToPerson.Concat(l.ToOther)).Ties).Type));
    }

    [Fact]
    public void Says_what_everyone_on_a_line_is_to_the_first_person()
    {
        // F and M are C1's and C2's parents. C1 adopted P; C2 is Q's parent, and Q is married to W. P is married to S, SF's child.
        List<KinTie> family =
        [
            Tie(F, C1), Tie(M, C1, order: 1), Tie(F, C2), Tie(M, C2, order: 1),
            Tie(C1, P, Vocabulary.Adopted), Tie(C2, Q), Tie(SF, S),
        ];
        KinCouple[] couples = [Spouses(P, S), Spouses(S, P), Spouses(W, Q)];

        Assert.Equal(
            new() { [F] = "grandfather", [M] = "grandmother", [C1] = "adoptive father", [C2] = "aunt" },
            Along(P, Q, family));
        Assert.Equal(
            new() { [F] = "grandfather", [M] = "grandmother", [C1] = "adoptive father", [C2] = "aunt", [Q] = "first cousin" },
            Along(P, W, family, couples));
        Assert.Equal(new() { [S] = "wife" }, Along(P, SF, family, couples));
        Assert.Equal(new() { [C2] = "daughter" }, Along(F, Q, family));
        Assert.Empty(Along(P, S, family, couples));
    }

    [Fact]
    public void Says_what_the_child_two_co_parents_share_is_to_the_first_person()
    {
        // P and Q have the child X. C1 is P's parent and Z's.
        List<KinTie> family = [Tie(P, X), Tie(Q, X), Tie(C1, P), Tie(C1, Z)];

        Assert.Equal(new() { [X] = "child" }, Along(P, Q, family));
        Assert.Equal(new() { [X] = "child", [C2] = "daughter" }, Along(P, Q, [.. family, Tie(P, C2), Tie(Q, C2)]));
        Assert.Equal(new() { [C1] = "father", [P] = "sibling", [X] = "sibling's child" }, Along(Z, Q, family));
        // Z and X share C1 alone, and both have another parent; so do Z's child R and X.
        List<KinTie> halves = [Tie(C1, X), Tie(Q, X), Tie(C1, Z), Tie(M, Z, order: 1), Tie(Z, R)];
        Assert.Equal(new() { [C1] = "father", [X] = "half-sibling" }, Along(Z, Q, halves));
        Assert.Equal(new() { [C1] = "grandfather", [Z] = "parent", [X] = "parent's half-sibling" }, Along(R, Q, halves));
        Assert.Equal(new() { [Q] = "co-parent", [X] = "child" }, Along(P, R, [.. family, Tie(R, Q)]));
    }

    private static Dictionary<Guid, string> Along(Guid person, Guid other, IEnumerable<KinTie> ties, params KinCouple[] couples)
    {
        Dictionary<Guid, string> sexes = new()
        {
            [F] = Vocabulary.Male, [M] = Vocabulary.Female, [C1] = Vocabulary.Male, [C2] = Vocabulary.Female, [S] = Vocabulary.Female,
        };
        return new(KinWords.Along(Assert.Single(Find(person, other, ties, couples)), person, other, sexes.GetValueOrDefault));
    }

    [Fact]
    public void Puts_a_full_relation_before_a_half_one_as_far_away()
    {
        // P and Q are half first cousins through F by birth, and first cousins through G and H, who adopted W.
        List<KinTie> family =
        [
            Tie(F, C1), Tie(M, C1, order: 1), Tie(F, C2), Tie(Z, C2, order: 1), Tie(C1, P), Tie(C2, Q),
            Tie(G, W, Vocabulary.Adopted), Tie(H, W, Vocabulary.Adopted, order: 1), Tie(G, V), Tie(H, V, order: 1),
            Tie(W, P, order: 1), Tie(V, Q, order: 1),
        ];

        Assert.Equal([false, true], Find(P, Q, family).Select(l => l.Half));
    }

    private static KinCouple Spouses(Guid person, Guid partner) => new(person, partner, Vocabulary.Spouse, false);

    private static IReadOnlyList<KinLine> Find(Guid person, Guid other, IEnumerable<KinTie> ties, params KinCouple[] couples) =>
        Kinships.Find(person, other, ties, couples);

    private static KinTie Tie(Guid parent, Guid child, string type = Vocabulary.Birth, int order = 0) =>
        new(Guid.NewGuid(), parent, child, type, order);

    private static IEnumerable<Guid> People(IReadOnlyList<KinStep> steps) => steps.Select(s => s.PersonId);

    private static Guid Id(int number) => new(number, 0, 0, new byte[8]);
}

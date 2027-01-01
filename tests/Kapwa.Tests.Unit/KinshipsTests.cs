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

    [Fact]
    public void Finds_lines_that_hold_only_if_two_people_are_one()
    {
        // P is C1's child, and C1 may be C2, whose parents are F and M. Q is C2's child.
        KinTie toC1 = Tie(C1, P);
        KinTie toC2 = Tie(F, C2);
        List<KinTie> family = [toC1, toC2, Tie(M, C2, order: 1), Tie(C2, Q)];
        FollowedMatch match = Match(C1, C2);

        foreach (FollowedMatch given in new[] { match, match with { PersonId = C2, OtherPersonId = C1 } })
        {
            KinMatchLine grandfather = Assert.Single(Through(P, F, family, [given]));
            Assert.Equal([given.PossibleMatchId], grandfather.PossibleMatchIds);
            Assert.Null(grandfather.Recorded);
            Assert.Equal([F], grandfather.Line.AncestorIds);
            Assert.Empty(grandfather.Line.ToOther);
            Assert.Equal([C1, P], People(grandfather.Line.ToPerson));
            Assert.Equal(toC2 with { ChildId = C1 }, Assert.Single(grandfather.Line.ToPerson[0].Ties));
            Assert.Equal(toC1, Assert.Single(grandfather.Line.ToPerson[1].Ties));
        }

        KinMatchLine grandchild = Assert.Single(Through(F, P, family, [match]));
        Assert.Equal([C1, P], People(grandchild.Line.ToOther));

        KinMatchLine siblings = Assert.Single(Through(P, Q, family, [match]));
        Assert.Equal([C1], siblings.Line.AncestorIds);
        Assert.Equal([P], People(siblings.Line.ToPerson));
        Assert.Equal([Q], People(siblings.Line.ToOther));
        Assert.Equal(C1, Assert.Single(siblings.Line.ToOther[0].Ties).ParentId);

        // The two compared are named as themselves, whichever of them has the parents.
        Assert.Equal([C1], People(Assert.Single(Through(C1, F, family, [match])).Line.ToPerson));
        Assert.Equal([C1], Assert.Single(Through(C1, Q, family, [match])).Line.AncestorIds);

        // Q is F's grandchild by record.
        Assert.Empty(Through(Q, F, family, [match]));
        Assert.Empty(Through(P, F, family, []));

        // C2 is W's child and V is Z's, so Z is above P only if C1 is C2 and W is V.
        List<KinTie> twice = [toC1, Tie(W, C2), Tie(Z, V)];
        Assert.Equal(2, Assert.Single(Through(P, Z, twice, [match, Match(W, V)])).PossibleMatchIds.Count);
        Assert.Empty(Through(P, Z, twice, [match]));
    }

    [Fact]
    public void Names_a_couple_recorded_on_the_other_of_a_pair()
    {
        // C1 may be C2, who is married to W, whose father is F.
        KinCouple wed = Spouses(C2, W);
        KinCouple[] couples = [wed, Spouses(W, C2)];
        FollowedMatch match = Match(C1, C2);

        KinMatchLine wife = Assert.Single(Through(C1, W, [], [match], couples));
        Assert.Equal([match.PossibleMatchId], wife.PossibleMatchIds);
        Assert.Equal(wed, wife.Recorded);
        Assert.Equal(new KinCouple(C1, W, Vocabulary.Spouse, false), wife.Line.Couple!.Couple);

        KinMatchLine husband = Assert.Single(Through(W, C1, [], [match], couples));
        Assert.Equal(Spouses(W, C2), husband.Recorded);
        Assert.Equal(Spouses(W, C1), husband.Line.Couple!.Couple);

        KinMatchLine fatherInLaw = Assert.Single(Through(C1, F, [Tie(F, W)], [match], wed));
        Assert.Equal(wed, fatherInLaw.Recorded);
        Assert.Equal([W], People(fatherInLaw.Line.ToPerson));

        // The wife as recorded, when it is she who may be the one with the father.
        FollowedMatch ofWife = Match(W, V);
        KinMatchLine throughWife = Assert.Single(Through(C2, F, [Tie(F, V)], [ofWife], wed));
        Assert.Equal([ofWife.PossibleMatchId], throughWife.PossibleMatchIds);
        Assert.Equal(wed, throughWife.Recorded);
        Assert.Equal([W], People(throughWife.Line.ToPerson));

        // Of two couples with one partner, that of the person compared.
        KinMatchLine both = Assert.Single(Through(
            C1, F, [Tie(F, V)], [match, ofWife], new KinCouple(C1, W, Vocabulary.Spouse, true), wed));
        Assert.Equal([ofWife.PossibleMatchId], both.PossibleMatchIds);
        Assert.True(both.Line.Couple!.Couple.Ended);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Leaves_out_lines_that_hold_with_one_person_of_a_pair(bool reversed)
    {
        FollowedMatch[] match = [Match(C1, C2)];

        IReadOnlyList<KinMatchLine> Given(Guid person, Guid other, KinTie[] ties, params KinCouple[] couples)
        {
            if (reversed)
            {
                Array.Reverse(ties);
                ties = [.. ties.Select((t, i) => t with { Order = i })];
                Array.Reverse(couples);
            }

            return [.. Through(person, other, ties, match, couples), .. Through(other, person, ties, match, couples)];
        }

        // A parent recorded for both.
        KinTie[] parent = [Tie(F, C1), Tie(F, C2, order: 1), Tie(Z, F), Tie(C2, Q)];
        Assert.Empty(Given(C1, F, [.. parent]));
        Assert.Empty(Given(C1, Z, [.. parent]));
        Assert.Empty(Given(Q, F, [.. parent]));

        // A child recorded with both as parents.
        KinTie[] child = [Tie(C1, P), Tie(C2, P, order: 1), Tie(P, Q), Tie(F, C2)];
        Assert.Empty(Given(C1, P, [.. child]));
        Assert.Empty(Given(C2, Q, [.. child]));
        Assert.Empty(Given(P, F, [.. child]));

        // A spouse recorded with both.
        KinCouple[] wed = [Spouses(C1, W), Spouses(W, C1), Spouses(C2, W), Spouses(W, C2)];
        Assert.Empty(Given(C1, W, [], [.. wed]));
        Assert.Empty(Given(C2, W, [], [.. wed]));
        Assert.Empty(Given(W, F, [Tie(F, C2)], [.. wed]));

        // A co-parent who has one child with each.
        KinTie[] shared = [Tie(C1, P), Tie(W, P, order: 1), Tie(C2, Q), Tie(W, Q, order: 1), Tie(F, C2)];
        Assert.Empty(Given(C1, W, [.. shared]));
        Assert.Empty(Given(C2, W, [.. shared]));
        Assert.Empty(Given(W, F, [.. shared]));

        // A foster parent recorded for both.
        KinTie[] foster = [Tie(G, C1, Vocabulary.Foster), Tie(G, C2, Vocabulary.Foster, order: 1)];
        Assert.Empty(Given(C1, G, [.. foster]));
        Assert.Empty(Given(C2, G, [.. foster]));
    }

    [Fact]
    public void Finds_a_foster_parent_recorded_on_the_other_of_a_pair()
    {
        FollowedMatch match = Match(C1, C2);
        KinTie foster = Tie(G, C2, Vocabulary.Foster);

        KinMatchLine line = Assert.Single(Through(C1, G, [foster], [match]));
        Assert.Equal([match.PossibleMatchId], line.PossibleMatchIds);
        Assert.Equal(foster with { ChildId = C1 }, Assert.Single(Assert.Single(line.Line.ToPerson).Ties));

        // A guardian by record is not the foster parent too.
        Assert.Equal(
            Vocabulary.Foster,
            Assert.Single(Assert.Single(Assert.Single(Through(C1, G, [foster, Tie(G, C1, Vocabulary.Guardian)], [match])).Line.ToPerson).Ties).Type);
    }

    [Fact]
    public void Names_only_the_matches_a_line_needs()
    {
        // P may be Q, C1's child. C1 may be C2, but is F's child by record.
        FollowedMatch needed = Match(P, Q);
        FollowedMatch idle = Match(C1, C2);
        List<KinTie> family = [Tie(C1, Q), Tie(F, C1)];

        KinMatchLine line = Assert.Single(Through(P, F, family, [needed, idle]));
        Assert.Equal([needed.PossibleMatchId], line.PossibleMatchIds);
        Assert.Equal([C1, P], People(line.Line.ToPerson));
        Assert.Equal([C2, P], People(Assert.Single(Through(P, F, [Tie(C2, Q), Tie(F, C2), Tie(Z, C1)], [needed, idle])).Line.ToPerson));

        // Both of a pair hold what is below them, and one of them what is above: that one is named.
        KinMatchLine either = Assert.Single(Through(P, F, [Tie(C1, Q), Tie(C2, Q, order: 1), Tie(F, C2)], [needed, idle]));
        Assert.Equal([needed.PossibleMatchId], either.PossibleMatchIds);
        Assert.Equal([C2, P], People(either.Line.ToPerson));
    }

    [Fact]
    public void Names_each_match_that_would_do_when_a_line_needs_one_of_several()
    {
        // P's parent is C1, who may be C2; G may be H. C1 is G's child and C2 is H's, and only H is Z's child, so either match makes Z
        // P's great-grandparent.
        FollowedMatch lower = Match(C1, C2);
        FollowedMatch upper = Match(G, H);
        List<KinTie> family = [Tie(C1, P), Tie(G, C1), Tie(H, C2), Tie(Z, H)];

        KinMatchLine line = Assert.Single(Through(P, Z, family, [lower, upper]));
        Assert.Equal([lower.PossibleMatchId, upper.PossibleMatchId], line.PossibleMatchIds);
        Assert.Equal(line.PossibleMatchIds, line.AlternativeMatchIds);
        Assert.Equal([G, C1, P], People(line.Line.ToPerson));

        // The same above a person whose own match the line needs as well.
        FollowedMatch first = Match(X, P);
        KinMatchLine longer = Assert.Single(Through(X, Z, family, [lower, upper, first]));
        Assert.Equal(new[] { first, lower, upper }.Select(m => m.PossibleMatchId), longer.PossibleMatchIds);
        Assert.Equal([lower.PossibleMatchId, upper.PossibleMatchId], longer.AlternativeMatchIds);
        Assert.Equal([G, C1, X], People(longer.Line.ToPerson));

        // Two such places on one line, where it takes a match at each: W is above P only by C1 and C2 or G and H, and by Z and V or U and T.
        FollowedMatch[] four = [lower, upper, Match(Z, V), Match(U, T)];
        KinMatchLine twice = Assert.Single(Through(P, W, [.. family, Tie(U, Z), Tie(T, V), Tie(W, T)], four));
        Assert.Equal(four.Select(m => m.PossibleMatchId), twice.PossibleMatchIds);
        Assert.Equal(twice.PossibleMatchIds, twice.AlternativeMatchIds);
        Assert.Equal([U, Z, G, C1, P], People(twice.Line.ToPerson));

        // A pair further up that holds by one of its people alone is no alternative.
        KinMatchLine above = Assert.Single(Through(P, W, [.. family, Tie(W, Z)], [lower, upper, Match(Z, V)]));
        Assert.Equal([lower.PossibleMatchId, upper.PossibleMatchId], above.PossibleMatchIds);
    }

    [Fact]
    public void Names_the_matches_of_both_parents_beside_their_childs_in_a_family_loaded_twice()
    {
        // P is the child of C1, whose parents are F and M. Loaded again, C2 and S are the children of G and H. S is P's uncle if C1 is C2,
        // and also if F is G and M is H.
        FollowedMatch ofChild = Match(C1, C2);
        FollowedMatch ofFather = Match(F, G);
        FollowedMatch ofMother = Match(M, H);
        List<KinTie> family =
        [
            Tie(C1, P), Tie(F, C1), Tie(M, C1, order: 1), Tie(G, C2), Tie(H, C2, order: 1), Tie(G, S), Tie(H, S, order: 1),
        ];

        foreach ((Guid person, Guid other) in new[] { (P, S), (S, P), (C1, S), (S, C1) })
        {
            KinMatchLine line = Assert.Single(Through(person, other, family, [ofChild, ofFather, ofMother]));
            Assert.Equal(
                new[] { ofChild, ofFather, ofMother }.Select(m => m.PossibleMatchId).Order(), line.PossibleMatchIds.Order());
            Assert.Equal(line.PossibleMatchIds, line.AlternativeMatchIds);
            Assert.Equal(2, line.Line.AncestorIds.Count);
            Assert.False(line.Line.Half);
        }

        // With one match of the parents alone both are needed.
        KinMatchLine parents = Assert.Single(Through(P, S, family, [ofFather, ofMother]));
        Assert.Equal([ofFather.PossibleMatchId, ofMother.PossibleMatchId], parents.PossibleMatchIds);
        Assert.Empty(parents.AlternativeMatchIds);
        Assert.Equal([ofChild.PossibleMatchId], Assert.Single(Through(P, S, family, [ofChild])).PossibleMatchIds);
    }

    [Fact]
    public void Links_two_parents_through_children_who_may_be_one()
    {
        // F is P's parent and M is Q's, and P may be Q.
        FollowedMatch match = Match(P, Q);
        KinTie ofM = Tie(M, Q);
        List<KinTie> family = [Tie(F, P), ofM];

        KinMatchLine line = Assert.Single(Through(F, M, family, [match, Match(F, T)]));
        Assert.Equal([match.PossibleMatchId], line.PossibleMatchIds);
        Assert.Null(line.Recorded);
        KinStep child = Assert.Single(line.Line.Couple!.Children);
        Assert.Equal(P, child.PersonId);
        Assert.Contains(ofM with { ChildId = P }, child.Ties);

        Assert.Empty(line.AlternativeMatchIds);

        // X is F's and W is M's, and they may be one as well: either pair of children would do.
        FollowedMatch second = Match(W, X);
        KinMatchLine two = Assert.Single(Through(F, M, [.. family, Tie(F, X, order: 1), Tie(M, W, order: 1)], [match, second]));
        Assert.Equal(new[] { match, second }.Select(m => m.PossibleMatchId).Order(), two.PossibleMatchIds.Order());
        Assert.Equal(two.PossibleMatchIds, two.AlternativeMatchIds);
        Assert.Equal([P, X], People(two.Line.Couple!.Children));

        // A child they have together by record settles it.
        Assert.Empty(Through(F, M, [.. family, Tie(F, X), Tie(M, X)], [match]));

        // T may be F. X is M's child with F, and Q's other parent is not recorded: only what the match gives is shown.
        FollowedMatch ofF = Match(T, F);
        KinMatchLine through = Assert.Single(Through(T, M, [.. family, Tie(F, X), Tie(M, X)], [ofF, match]));
        Assert.Equal([ofF.PossibleMatchId], through.PossibleMatchIds);
        Assert.Equal([X], People(through.Line.Couple!.Children));
    }

    [Fact]
    public void Gives_full_siblings_through_a_match_beside_recorded_half_siblings()
    {
        // C1 and C2 are F's children, by M and by Z, who may be one.
        FollowedMatch match = Match(M, Z);
        List<KinTie> family = [Tie(F, C1), Tie(M, C1, order: 1), Tie(F, C2), Tie(Z, C2, order: 1)];

        Assert.True(Assert.Single(Find(C1, C2, family)).Half);
        KinMatchLine line = Assert.Single(Through(C1, C2, family, [match]));
        Assert.Equal([match.PossibleMatchId], line.PossibleMatchIds);
        Assert.Equal([F, M], line.Line.AncestorIds);
        Assert.False(line.Line.Half);
        Assert.Equal([F, M], line.Line.ToOther[0].Ties.Select(t => t.ParentId));
        Assert.Equal([F, Z], Assert.Single(Through(C2, C1, family, [match])).Line.AncestorIds);
    }

    private static FollowedMatch Match(Guid person, Guid other) => new(Guid.NewGuid(), person, other);

    private static IReadOnlyList<KinMatchLine> Through(
        Guid person, Guid other, IEnumerable<KinTie> ties, FollowedMatch[] matches, params KinCouple[] couples) =>
        Kinships.FindThroughMatches(person, other, ties, couples, matches);

    private static KinCouple Spouses(Guid person, Guid partner) => new(person, partner, Vocabulary.Spouse, false);

    private static IReadOnlyList<KinLine> Find(Guid person, Guid other, IEnumerable<KinTie> ties, params KinCouple[] couples) =>
        Kinships.Find(person, other, ties, couples);

    private static KinTie Tie(Guid parent, Guid child, string type = Vocabulary.Birth, int order = 0) =>
        new(Guid.NewGuid(), parent, child, type, order);

    private static IEnumerable<Guid> People(IReadOnlyList<KinStep> steps) => steps.Select(s => s.PersonId);

    private static Guid Id(int number) => new(number, 0, 0, new byte[8]);
}

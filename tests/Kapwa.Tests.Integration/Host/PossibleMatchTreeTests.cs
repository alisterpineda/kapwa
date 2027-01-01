using Kapwa.Core;
using Kapwa.Core.Reads;
using Kapwa.Core.Services;

using Xunit;

using static Kapwa.Tests.Integration.Support.LivingSettings;

namespace Kapwa.Tests.Integration.Host;

// How the tree, and what is worked out from family ties, treats two people who may be the same person.
public class PossibleMatchTreeTests(PostgresFixture postgres)
{
    [Fact]
    public async Task The_pedigree_fills_an_empty_parent_slot_through_a_followed_match()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using TestTree tree = await TestTree.CreateAsync(postgres, ct);
        Guid child = await tree.PersonAsync("Child", "male");
        Guid mother = await tree.PersonAsync("Mother", "female");
        Guid woman = await tree.PersonAsync("Woman", "female");
        Guid brother = await tree.PersonAsync("Brother", "male");
        Guid grandfather = await tree.PersonAsync("Grandfather", "male");
        Guid grandmother = await tree.PersonAsync("Grandmother", "female");
        Guid beyond = await tree.PersonAsync("Beyond", "female");
        await tree.ParentsAsync(child, mother);
        await tree.ParentsAsync(woman, grandfather, grandmother);
        await tree.ParentsAsync(brother, grandfather, grandmother);
        await tree.ParentsAsync(grandmother, beyond);
        Guid match = await tree.MatchAsync(mother, woman);

        PedigreeView followed = await PedigreeAsync(child);
        Assert.Equal(
            [(1, child, null), (3, mother, null), (6, grandfather, "Woman"), (7, grandmother, "Woman"), (15, beyond, null)],
            SlotsOf(followed));
        PossibleMatchPersonView through = followed.Slots.Single(s => s.Number == 7).ThroughMatch!;
        Assert.Equal((match, woman), (through.PossibleMatchId, through.PersonId));
        PedigreeSlotView ofMother = followed.Slots.Single(s => s.Number == 3);
        Assert.Equal((0, 0), (ofMother.Siblings, ofMother.MoreParents));

        // A read that ends at the mother says that she has parents to show.
        Assert.True((await PedigreeAsync(child, 2)).Slots.Single(s => s.Number == 3).ParentsBeyond);

        // The tree centred on her, or on the woman she may be, starts from the same parents.
        Assert.Equal([(1, mother, null), (2, grandfather, "Woman"), (3, grandmother, "Woman"), (7, beyond, null)], SlotsOf(await PedigreeAsync(mother)));
        Assert.Equal([(1, woman, null), (2, grandfather, null), (3, grandmother, null), (7, beyond, null)], SlotsOf(await PedigreeAsync(woman)));

        await tree.SetStatusAsync(match, Vocabulary.Disproven);
        Assert.Equal([(1, child, null), (3, mother, null)], SlotsOf(await PedigreeAsync(child)));
        Assert.False((await PedigreeAsync(child, 2)).Slots.Single(s => s.Number == 3).ParentsBeyond);
        await tree.SetStatusAsync(match, null);
        Guid second = await tree.MatchAsync(mother, await tree.PersonAsync("Another", "female"));
        Assert.Equal([(1, child, null), (3, mother, null)], SlotsOf(await PedigreeAsync(child)));
        await tree.SetStatusAsync(second, Vocabulary.Disproven);

        // Her own father keeps his slot.
        Guid father = await tree.PersonAsync("Father", "male");
        await tree.ParentsAsync(mother, father);
        Assert.Equal(
            [(1, child, null), (3, mother, null), (6, father, null), (7, grandmother, "Woman"), (15, beyond, null)],
            SlotsOf(await PedigreeAsync(child)));

        async Task<PedigreeView> PedigreeAsync(Guid personId, int generations = PedigreeService.DefaultGenerations) =>
            (await tree.Get<PedigreeService>().GetAsync(tree.Actor, personId, generations, ct))!;
    }

    [Fact]
    public async Task Nobody_comes_through_a_match_as_their_own_parent_or_into_both_slots()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using TestTree tree = await TestTree.CreateAsync(postgres, ct);

        // The man he may be is recorded as his son.
        Guid man = await tree.PersonAsync("Man", "male");
        Guid son = await tree.PersonAsync("Son", "male");
        Guid wife = await tree.PersonAsync("Wife", "female");
        await tree.ParentsAsync(son, man, wife);
        await tree.MatchAsync(man, son);

        // A parent of unknown sex takes the father's slot alone, and the mother's beside a father.
        Guid girl = await tree.PersonAsync("Girl", "female");
        Guid namesake = await tree.PersonAsync("Namesake", "female");
        Guid parent = await tree.PersonAsync("Parent", "unknown");
        Guid father = await tree.PersonAsync("Father", "male");
        await tree.ParentsAsync(girl, parent);
        await tree.ParentsAsync(namesake, father, parent);
        await tree.MatchAsync(girl, namesake);

        PedigreeService pedigrees = tree.Get<PedigreeService>();
        Assert.Equal([(1, man, null), (3, wife, "Son")], SlotsOf((await pedigrees.GetAsync(tree.Actor, man, 2, ct))!));
        Assert.Equal([(1, girl, null), (2, parent, null)], SlotsOf((await pedigrees.GetAsync(tree.Actor, girl, 2, ct))!));
    }

    [Fact]
    public async Task The_descendants_read_adds_the_families_of_whom_a_person_may_be()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using TestTree tree = await TestTree.CreateAsync(postgres, ct);
        Guid father = await tree.PersonAsync("Father", "male");
        Guid daughter = await tree.PersonAsync("Daughter", "female");
        Guid husband = await tree.PersonAsync("Husband", "male");
        Guid child = await tree.PersonAsync("Child", "male");
        Guid woman = await tree.PersonAsync("Woman", "female");
        Guid otherHusband = await tree.PersonAsync("Other Husband", "male");
        Guid first = await tree.PersonAsync("First", "female");
        Guid second = await tree.PersonAsync("Second", "male");
        await tree.ParentsAsync(daughter, father);
        await tree.ParentsAsync(first, woman, otherHusband);
        await tree.ParentsAsync(second, woman, otherHusband);
        await tree.FactAsync("birth", "1900", (first, Vocabulary.Child));
        await tree.FactAsync("birth", "1902", (second, Vocabulary.Child));
        await tree.FactAsync("marriage", "1899", (woman, Vocabulary.Spouse), (otherHusband, Vocabulary.Spouse));
        Guid match = await tree.MatchAsync(daughter, woman);

        // Only the other woman has children yet.
        Assert.True((await DaughterAsync(1)).ChildrenBeyond);
        await tree.ParentsAsync(child, daughter, husband);
        await tree.FactAsync("marriage", "1905", (daughter, Vocabulary.Spouse), (husband, Vocabulary.Spouse));

        DescendantView drawn = await DaughterAsync(2);
        Assert.Equal([("couple", "Husband", "Child", null), ("couple", "Other Husband", "First,Second", "Woman")], FamiliesOf(drawn));
        PossibleMatchPersonView through = drawn.Families[1].ThroughMatch!;
        Assert.Equal((match, woman), (through.PossibleMatchId, through.PersonId));
        Assert.Equal("1899", Assert.Single(drawn.Families[1].Couple!.Marks).Date?.Normalized);

        // Her families are the same with the tree centred on her.
        Assert.Equal(FamiliesOf(drawn), FamiliesOf((await tree.Get<DescendantsService>().GetAsync(tree.Actor, daughter, 1, ct))!.Root));

        // A child of both is in her own family alone, and a couple recorded on both people is two families.
        await tree.ParentsAsync(first, daughter);
        await tree.FactAsync("marriage", "1899", (daughter, Vocabulary.Spouse), (otherHusband, Vocabulary.Spouse));
        Assert.Equal(
            [
                ("couple", "Other Husband", "", null),
                ("couple", "Husband", "Child", null),
                ("coParents", "Woman,Other Husband", "First", null),
                ("couple", "Other Husband", "Second", "Woman"),
            ],
            FamiliesOf(await DaughterAsync(2)));

        await tree.SetStatusAsync(match, Vocabulary.Disproven);
        Assert.DoesNotContain(FamiliesOf(await DaughterAsync(2)), f => f.Through is not null);

        async Task<DescendantView> DaughterAsync(int generations) =>
            (await tree.Get<DescendantsService>().GetAsync(tree.Actor, father, generations, ct))!.Root.Families.Single().Children.Single();
    }

    [Fact]
    public async Task Nobody_is_drawn_as_their_own_child_or_partner_through_a_match()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using TestTree tree = await TestTree.CreateAsync(postgres, ct);
        Guid woman = await tree.PersonAsync("Woman", "female");
        Guid daughter = await tree.PersonAsync("Daughter", "female");
        await tree.ParentsAsync(daughter, woman);
        await tree.MatchAsync(woman, daughter);
        Guid man = await tree.PersonAsync("Man", "male");
        Guid namesake = await tree.PersonAsync("Namesake", "male");
        await tree.FactAsync("marriage", "1900", (man, Vocabulary.Spouse), (namesake, Vocabulary.Spouse));
        await tree.MatchAsync(man, namesake);
        Guid father = await tree.PersonAsync("Father", "male");
        await tree.ParentsAsync(daughter, father);

        DescendantsService descendants = tree.Get<DescendantsService>();
        Assert.Empty((await descendants.GetAsync(tree.Actor, daughter, 1, ct))!.Root.Families);
        Assert.False((await descendants.GetAsync(tree.Actor, father, 1, ct))!.Root.Families.Single().Children.Single().ChildrenBeyond);
        Assert.Equal([("couple", "Namesake", "", null)], FamiliesOf((await descendants.GetAsync(tree.Actor, man, 1, ct))!.Root));
    }

    [Fact]
    public async Task A_guest_sees_nothing_of_a_masked_person_through_a_match()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using TestInstance instance = await TestInstance.CreateAsync(postgres);
        Guid daughter = await PersonAsync("Daughter", "female", "death", 1990);
        Guid woman = await PersonAsync("Hidden Woman", "female", "birth", DateTime.UtcNow.Year - 60);
        Guid childOfWoman = await PersonAsync("Child", "female", "birth", DateTime.UtcNow.Year - 30);
        Guid fatherOfWoman = await PersonAsync("Father", "male", "death", 1985);
        await instance.ParentAsync(woman, childOfWoman, ct);
        await instance.ParentAsync(fatherOfWoman, woman, ct);
        await WebTestClient.CreateAsync(instance.Editor, $"/api/persons/{daughter}/possible-matches", new { otherPersonId = woman }, ct);
        await SetGuestsAsync(instance.Admin, Audience("masked"), ct);

        foreach (string read in new[] { "descendants", "pedigree" })
        {
            string url = $"/api/persons/{daughter}/{read}";
            Assert.Contains("Hidden Woman", (await WebTestClient.GetOkAsync(instance.Editor, url, ct)).GetRawText());
            string guest = (await WebTestClient.GetOkAsync(instance.Guest, url, ct)).GetRawText();
            Assert.Contains(daughter.ToString(), guest);
            Assert.All(new[] { woman, childOfWoman, fatherOfWoman }, person => Assert.DoesNotContain(person.ToString(), guest));
            Assert.DoesNotContain("Hidden", guest);
        }

        async Task<Guid> PersonAsync(string name, string sex, string fact, int year)
        {
            Guid person = await instance.PersonAsync(name, sex, ct);
            await WebTestClient.SendOkAsync(instance.Editor, HttpMethod.Post, $"/api/persons/{person}/facts", new { type = fact, date = $"{year}" }, ct);
            return person;
        }
    }

    [Fact]
    public async Task Someone_to_meet_does_not_count_an_ancestor_through_a_match_as_one()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using TestTree tree = await TestTree.CreateAsync(postgres, ct);
        Guid reader = await tree.PersonAsync("Reader", "female");
        Guid father = await tree.PersonAsync("Father", "male");
        Guid man = await tree.PersonAsync("Man", "male");
        Guid grandfather = await tree.PersonAsync("Grandfather", "male");
        Guid stranger = await tree.PersonAsync("Stranger", "male");
        await tree.ParentsAsync(reader, father);
        await tree.ParentsAsync(man, grandfather);
        await tree.MatchAsync(father, man);
        await tree.FactAsync("death", "1890", (grandfather, Vocabulary.Subject));
        await tree.FactAsync("death", "1891", (stranger, Vocabulary.Subject));
        Assert.Contains(grandfather, (await tree.Get<PedigreeService>().GetAsync(tree.Actor, reader, 3, ct))!.Slots.Select(s => s.PersonId));

        HomeService home = tree.Get<HomeService>();
        Guid?[] met =
        [
            await home.SomeoneToMeetAsync(tree.Actor, "2026-12-30", reader, ct),
            await home.SomeoneToMeetAsync(tree.Actor, "2026-12-31", reader, ct),
        ];

        Assert.Equivalent(new Guid?[] { grandfather, stranger }, met, strict: true);
    }

    [Fact]
    public async Task A_match_gives_no_evidence_of_who_has_died()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using TestInstance instance = await TestInstance.CreateAsync(postgres);
        Guid undated = await instance.PersonAsync("Undated", "female", ct);
        Guid old = await instance.PersonAsync("Old", "female", ct);
        Guid child = await instance.PersonAsync("Child", "male", ct);
        await WebTestClient.SendOkAsync(instance.Editor, HttpMethod.Post, $"/api/persons/{old}/facts", new { type = "birth", date = "1790" }, ct);
        Assert.Equal("unknown", await StatusAsync(undated));

        await WebTestClient.CreateAsync(instance.Editor, $"/api/persons/{undated}/possible-matches", new { otherPersonId = old }, ct);
        Assert.Equal("unknown", await StatusAsync(undated));

        // The relationship has everyone's status worked out again, with the match in place.
        await instance.ParentAsync(old, child, ct);

        Assert.Equal("deceased", await StatusAsync(child));
        Assert.Equal("unknown", await StatusAsync(undated));

        async Task<string?> StatusAsync(Guid person) =>
            (await WebTestClient.GetOkAsync(instance.Editor, $"/api/persons/{person}", ct)).GetProperty("lifeStatus").GetProperty("status").GetString();
    }

    // Each slot with the person in it and the name of whom they came through.
    private static (long Number, Guid PersonId, string? Through)[] SlotsOf(PedigreeView view) =>
        [.. view.Slots.Select(s => (s.Number, s.PersonId, s.ThroughMatch?.Untrusted.NameAsWritten))];

    // Each family's kind, other parents and children, and whose it is when it came through a match.
    private static (string Kind, string CoParents, string Children, string? Through)[] FamiliesOf(DescendantView person) =>
    [
        .. person.Families.Select(f => (
            f.Kind,
            string.Join(',', f.CoParents.Select(p => p.Untrusted.NameAsWritten)),
            string.Join(',', f.Children.Select(c => c.Person.Untrusted.NameAsWritten)),
            f.ThroughMatch?.Untrusted.NameAsWritten)),
    ];
}

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

using Kapwa.Core;
using Kapwa.Core.Model;
using Kapwa.Core.Services;
using Kapwa.Core.Writes;

using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Kapwa.Tests.Integration.Host;

public class KinshipTests(PostgresFixture postgres)
{
    [Fact]
    public async Task The_read_says_how_two_people_are_related_and_what_each_link_rests_on()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using Tree tree = await Tree.CreateAsync(postgres);

        // A married couple have the children A and B, and a third by a disproven link. C is A's child; D is B's and E is D's.
        Guid g1 = await tree.PersonAsync("Gregorio", "male", ct);
        Guid g2 = await tree.PersonAsync("Gloria", "female", ct);
        Guid a = await tree.PersonAsync("Ana", "female", ct);
        Guid b = await tree.PersonAsync("Berto", "male", ct);
        Guid c = await tree.PersonAsync("Carlos", "male", ct);
        Guid d = await tree.PersonAsync("Dina", "female", ct);
        Guid e = await tree.PersonAsync("Elias", "male", ct);
        Guid x = await tree.PersonAsync("Ximena", "female", ct);
        await tree.MarriageAsync(g1, g2, ct);
        await tree.LinksAsync(
            ct,
            (g1, a, Vocabulary.Birth, "challenged"), (g2, a, Vocabulary.Birth, null),
            (g1, b, Vocabulary.Birth, null), (g2, b, Vocabulary.Birth, null),
            (g1, x, Vocabulary.Birth, "disproven"),
            (b, d, Vocabulary.Birth, null),
            (d, e, Vocabulary.Adopted, null));
        (Guid citationId, _) = await WebTestClient.SaveCitationAsync(tree.Editor, new { title = "Baptisms" }, new { locator = "p. 4" }, ct);
        HttpResponseMessage added = await WebTestClient.SendJsonAsync(
            tree.Editor, HttpMethod.Post, $"/api/persons/{a}/relatives", new { relation = "child", personId = c, citations = new[] { new { citationId } } }, ct);
        Assert.Equal(HttpStatusCode.OK, added.StatusCode);

        JsonElement answer = await tree.KinshipAsync(c, e, ct);

        Assert.Equal(c, answer.GetProperty("personId").GetGuid());
        Assert.Equal(e, answer.GetProperty("otherPersonId").GetGuid());
        Assert.Equal(0, answer.GetProperty("more").GetInt32());
        JsonElement connection = Assert.Single(answer.GetProperty("connections").EnumerateArray());
        Assert.Equal("first cousin once removed", connection.GetProperty("kin").GetString());
        Assert.Equal(new[] { g1, g2 }.Order(), connection.GetProperty("ancestorIds").EnumerateArray().Select(i => i.GetGuid()).Order());
        Assert.Equal(JsonValueKind.Null, connection.GetProperty("couple").ValueKind);
        // The grandparents are married, though no way runs through them as a couple.
        JsonElement grandparents = Assert.Single(answer.GetProperty("couples").EnumerateArray());
        Assert.Equal(
            new[] { g1, g2 }.Order(),
            new[] { grandparents.GetProperty("personId").GetGuid(), grandparents.GetProperty("partnerPersonId").GetGuid() }.Order());
        Assert.Equal(Vocabulary.Spouse, grandparents.GetProperty("relation").GetString());
        Assert.False(grandparents.GetProperty("ended").GetBoolean());
        Assert.True(grandparents.GetProperty("unsourced").GetBoolean());
        Assert.Equal("grandparents", connection.GetProperty("shared").GetProperty("toPerson").GetString());
        Assert.Equal("great-grandparents", connection.GetProperty("shared").GetProperty("toOther").GetString());
        Assert.Equal(
            new Dictionary<Guid, string?> { [g1] = "grandfather", [g2] = "grandmother", [a] = "mother", [b] = "uncle", [d] = "first cousin" },
            connection.GetProperty("kinOf").EnumerateObject().ToDictionary(k => Guid.Parse(k.Name), k => k.Value.GetString()));
        Assert.Equal([a, c], StepPeople(connection, "toPerson"));
        Assert.Equal([b, d, e], StepPeople(connection, "toOther"));
        Assert.Equal(
            new[] { g1, g2, a, b, c, d, e }.Order(),
            answer.GetProperty("people").EnumerateArray().Select(p => p.GetProperty("personId").GetGuid()).Order());

        JsonElement[] links = [.. new[] { "toPerson", "toOther" }
            .SelectMany(side => connection.GetProperty(side).EnumerateArray())
            .SelectMany(step => step.GetProperty("links").EnumerateArray())];
        Assert.Equal(7, links.Length);
        JsonElement challenged = Assert.Single(links, l => l.GetProperty("status").ValueKind != JsonValueKind.Null);
        Assert.Equal("challenged", challenged.GetProperty("status").GetString());
        Assert.Equal(g1, challenged.GetProperty("parentPersonId").GetGuid());
        JsonElement adopted = Assert.Single(links, l => l.GetProperty("relationshipType").GetString() != Vocabulary.Birth);
        Assert.Equal(Vocabulary.Adopted, adopted.GetProperty("relationshipType").GetString());
        Assert.Equal(d, adopted.GetProperty("parentPersonId").GetGuid());
        JsonElement sourced = Assert.Single(links, l => !l.GetProperty("unsourced").GetBoolean());
        Assert.Equal(a, sourced.GetProperty("parentPersonId").GetGuid());
        Assert.Equal(
            (await added.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("relationshipId").GetGuid(),
            sourced.GetProperty("relationshipId").GetGuid());

        Assert.Empty((await tree.KinshipAsync(c, x, ct)).GetProperty("connections").EnumerateArray());
        Assert.Empty((await tree.KinshipAsync(g1, x, ct)).GetProperty("connections").EnumerateArray());
    }

    [Fact]
    public async Task The_read_takes_couples_from_their_facts()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using Tree tree = await Tree.CreateAsync(postgres);

        async Task<(Guid Husband, Guid Wife)> PairAsync() =>
            (await tree.PersonAsync("Husband", "male", ct), await tree.PersonAsync("Wife", "female", ct));

        (Guid Husband, Guid Wife) married = await PairAsync();
        (Guid Husband, Guid Wife) divorced = await PairAsync();
        (Guid Husband, Guid Wife) separated = await PairAsync();
        (Guid Husband, Guid Wife) parents = await PairAsync();
        Guid child = await tree.PersonAsync("Child", "male", ct);

        (Guid citationId, _) = await WebTestClient.SaveCitationAsync(tree.Editor, new { title = "Marriages" }, new { locator = "p. 1" }, ct);
        HttpResponseMessage added = await WebTestClient.SendJsonAsync(
            tree.Editor,
            HttpMethod.Post,
            $"/api/persons/{married.Husband}/facts",
            new { type = Vocabulary.Marriage, date = "1900", otherPersonId = married.Wife, citations = new[] { new { citationId } } },
            ct);
        Assert.Equal(HttpStatusCode.OK, added.StatusCode);
        await tree.MarriageAsync(divorced.Husband, divorced.Wife, ct);
        await tree.CoupleFactAsync(Vocabulary.Divorce, "1910", divorced.Husband, divorced.Wife, ct);
        await tree.MarriageAsync(separated.Husband, separated.Wife, ct);
        await tree.CoupleFactAsync(Vocabulary.Separation, "1910", separated.Husband, separated.Wife, ct);
        // Entered with the undated child first and the elder last.
        Guid younger = await tree.PersonAsync("Younger", "female", ct);
        Guid elder = await tree.PersonAsync("Elder", "female", ct);
        foreach ((Guid born, string date) in new[] { (younger, "1905"), (elder, "1901") })
        {
            HttpResponseMessage birth = await WebTestClient.SendJsonAsync(
                tree.Editor, HttpMethod.Post, $"/api/persons/{born}/facts", new { type = Vocabulary.Birth, date }, ct);
            Assert.Equal(HttpStatusCode.OK, birth.StatusCode);
        }

        foreach (Guid shared in new[] { child, younger, elder })
        {
            await tree.LinksAsync(ct, (parents.Husband, shared, Vocabulary.Birth, null), (parents.Wife, shared, Vocabulary.Birth, null));
        }

        async Task<(string? Kin, JsonElement Couple, JsonElement Answer)> OnlyAsync((Guid Husband, Guid Wife) pair)
        {
            JsonElement answer = await tree.KinshipAsync(pair.Husband, pair.Wife, ct);
            JsonElement connection = Assert.Single(answer.GetProperty("connections").EnumerateArray());
            JsonElement couple = connection.GetProperty("couple");
            Assert.Equal("person", couple.GetProperty("side").GetString());
            Assert.Equal(pair.Wife, couple.GetProperty("partnerPersonId").GetGuid());
            return (connection.GetProperty("kin").GetString(), couple, answer);
        }

        (string? kin, JsonElement couple, _) = await OnlyAsync(married);
        Assert.Equal("wife", kin);
        Assert.Equal(Vocabulary.Spouse, couple.GetProperty("relation").GetString());
        Assert.False(couple.GetProperty("ended").GetBoolean());
        Assert.False(couple.GetProperty("unsourced").GetBoolean());
        Assert.Empty(couple.GetProperty("children").EnumerateArray());

        (kin, couple, _) = await OnlyAsync(divorced);
        Assert.Equal("former wife", kin);
        Assert.True(couple.GetProperty("ended").GetBoolean());
        Assert.True(couple.GetProperty("unsourced").GetBoolean());

        (kin, couple, _) = await OnlyAsync(separated);
        Assert.Equal("wife", kin);
        Assert.False(couple.GetProperty("ended").GetBoolean());

        (kin, couple, JsonElement answer) = await OnlyAsync(parents);
        Assert.Equal("co-parent", kin);
        Assert.Empty(answer.GetProperty("couples").EnumerateArray());
        Assert.Equal(Vocabulary.CoParent, couple.GetProperty("relation").GetString());
        Assert.False(couple.GetProperty("unsourced").GetBoolean());
        JsonElement[] children = [.. couple.GetProperty("children").EnumerateArray()];
        Assert.Equal([elder, younger, child], children.Select(c => c.GetProperty("personId").GetGuid()));
        Assert.All(children, c => Assert.Equal(2, c.GetProperty("links").GetArrayLength()));
        Assert.Contains(answer.GetProperty("people").EnumerateArray(), p => p.GetProperty("personId").GetGuid() == child);
    }

    [Fact]
    public async Task What_only_a_private_citation_backs_is_not_called_unsourced()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using Tree tree = await Tree.CreateAsync(postgres);
        Guid husband = await tree.PersonAsync("Husband", "male", ct);
        Guid wife = await tree.PersonAsync("Wife", "female", ct);
        Guid child = await tree.PersonAsync("Child", "male", ct);
        (Guid citationId, _) = await WebTestClient.SaveCitationAsync(
            tree.Editor, new { title = "Letters" }, new { locator = "p. 2", isPrivate = true }, ct);
        var citations = new[] { new { citationId } };
        HttpResponseMessage related = await WebTestClient.SendJsonAsync(
            tree.Editor, HttpMethod.Post, $"/api/persons/{husband}/relatives", new { relation = "child", personId = child, citations }, ct);
        Assert.Equal(HttpStatusCode.OK, related.StatusCode);
        HttpResponseMessage married = await WebTestClient.SendJsonAsync(
            tree.Editor, HttpMethod.Post, $"/api/persons/{husband}/facts", new { type = Vocabulary.Marriage, date = "1900", otherPersonId = wife, citations }, ct);
        Assert.Equal(HttpStatusCode.OK, married.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await tree.Guest.GetAsync($"/api/citations/{citationId}", ct)).StatusCode);

        JsonElement son = Assert.Single((await tree.KinshipAsync(husband, child, ct)).GetProperty("connections").EnumerateArray());
        Assert.False(son.GetProperty("toOther")[0].GetProperty("links")[0].GetProperty("unsourced").GetBoolean());
        JsonElement spouse = Assert.Single((await tree.KinshipAsync(husband, wife, ct)).GetProperty("connections").EnumerateArray());
        Assert.False(spouse.GetProperty("couple").GetProperty("unsourced").GetBoolean());
    }

    [Fact]
    public async Task The_read_refuses_and_follows_merges()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using Tree tree = await Tree.CreateAsync(postgres);
        Guid parent = await tree.PersonAsync("Parent", "female", ct);
        Guid child = await tree.PersonAsync("Child", "male", ct);
        Guid duplicate = await tree.PersonAsync("Child again", "male", ct);
        await tree.LinksAsync(ct, (parent, child, Vocabulary.Birth, null));

        foreach (string url in new[] { $"/api/persons/{Guid.NewGuid()}/kinship?to={child}", $"/api/persons/{child}/kinship?to={Guid.NewGuid()}" })
        {
            await RefusedAsync(tree.Guest, url, HttpStatusCode.NotFound, "person_not_found", ct);
        }

        await RefusedAsync(tree.Guest, $"/api/persons/{child}/kinship?to={child}", HttpStatusCode.BadRequest, "invalid_value", ct);

        await WebTestClient.MergePersonAsync(tree.Editor, duplicate, child, ct);

        JsonElement answer = await tree.KinshipAsync(parent, duplicate, ct);
        Assert.Equal(child, answer.GetProperty("otherPersonId").GetGuid());
        Assert.Equal("son", Assert.Single(answer.GetProperty("connections").EnumerateArray()).GetProperty("kin").GetString());
        Assert.Equal(child, (await tree.KinshipAsync(duplicate, parent, ct)).GetProperty("personId").GetGuid());
        await RefusedAsync(tree.Guest, $"/api/persons/{child}/kinship?to={duplicate}", HttpStatusCode.BadRequest, "invalid_value", ct);

        using HttpClient anonymous = WebTestClient.Anonymous(tree.Factory);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync($"/api/persons/{parent}/kinship?to={child}", ct)).StatusCode);
    }

    [Fact]
    public async Task The_read_gives_ten_ways_and_counts_the_rest()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using Tree tree = await Tree.CreateAsync(postgres);
        Guid p = await tree.PersonAsync("P", "male", ct);
        Guid q = await tree.PersonAsync("Q", "male", ct);
        List<(Guid, Guid, string, string?)> links = [];
        for (int n = 0; n < 12; n++)
        {
            Guid grandparent = await tree.PersonAsync($"G{n}", "male", ct);
            Guid ofP = await tree.PersonAsync($"C{n}", "male", ct);
            Guid ofQ = await tree.PersonAsync($"D{n}", "female", ct);
            links.AddRange(
            [
                (grandparent, ofP, Vocabulary.Birth, null), (grandparent, ofQ, Vocabulary.Birth, null),
                (ofP, p, Vocabulary.Birth, null), (ofQ, q, Vocabulary.Birth, null),
            ]);
        }

        await tree.LinksAsync(ct, [.. links]);

        JsonElement answer = await tree.KinshipAsync(p, q, ct);

        Assert.Equal(10, answer.GetProperty("connections").GetArrayLength());
        Assert.Equal(2, answer.GetProperty("more").GetInt32());
        Assert.All(answer.GetProperty("connections").EnumerateArray(), c => Assert.Equal("first cousin", c.GetProperty("kin").GetString()));
        // The two, and the three people each connection given names.
        Assert.Equal(32, answer.GetProperty("people").GetArrayLength());
    }

    [Fact]
    public async Task The_read_follows_a_possible_match_after_what_holds_without_it()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using Tree tree = await Tree.CreateAsync(postgres);

        // P and Q are second cousins through G, by P's mother and Q's father. P's father may be a man whose father H is the father of Q's mother.
        Guid g = await tree.PersonAsync("G", "male", ct);
        Guid h = await tree.PersonAsync("H", "male", ct);
        Guid p = await tree.PersonAsync("P", "male", ct);
        Guid q = await tree.PersonAsync("Q", "male", ct);
        Guid father = await tree.PersonAsync("Father", "male", ct);
        Guid man = await tree.PersonAsync("Man", "male", ct);
        Guid mother = await tree.PersonAsync("Mother", "female", ct);
        Guid mothersSide = await tree.PersonAsync("P's mother", "female", ct);
        Guid fathersSide = await tree.PersonAsync("Q's father", "male", ct);
        Guid above = await tree.PersonAsync("Above P's mother", "male", ct);
        Guid beside = await tree.PersonAsync("Above Q's father", "female", ct);
        await tree.LinksAsync(
            ct,
            (g, above, Vocabulary.Birth, null), (g, beside, Vocabulary.Birth, null),
            (above, mothersSide, Vocabulary.Birth, null), (beside, fathersSide, Vocabulary.Birth, null),
            (mothersSide, p, Vocabulary.Birth, null), (fathersSide, q, Vocabulary.Birth, null),
            (father, p, Vocabulary.Birth, null), (mother, q, Vocabulary.Birth, null),
            (h, man, Vocabulary.Birth, "challenged"), (h, mother, Vocabulary.Birth, null));
        Guid match = await tree.MatchAsync(father, man, ct);

        JsonElement answer = await tree.KinshipAsync(p, q, ct);

        JsonElement[] connections = [.. answer.GetProperty("connections").EnumerateArray()];
        Assert.Equal(["second cousin", "first cousin"], connections.Select(c => c.GetProperty("kin").GetString()));
        Assert.Empty(connections[0].GetProperty("possibleMatchIds").EnumerateArray());
        Assert.All(LinksOf(connections[0]), l => Assert.Empty(l.GetProperty("possibleMatchIds").EnumerateArray()));
        Assert.Equal([match], IdsOf(connections[1]));
        Assert.Equal([father, p], StepPeople(connections[1], "toPerson"));
        JsonElement through = Assert.Single(LinksOf(connections[1]), l => IdsOf(l).Length > 0);
        Assert.Equal([match], IdsOf(through));
        Assert.Equal(h, through.GetProperty("parentPersonId").GetGuid());
        Assert.Equal("challenged", through.GetProperty("status").GetString());
        JsonElement named = Assert.Single(answer.GetProperty("possibleMatches").EnumerateArray());
        Assert.Equal((match, father, man), MatchOf(named));
        Guid[] people = [.. answer.GetProperty("people").EnumerateArray().Select(x => x.GetProperty("personId").GetGuid())];
        Assert.Contains(man, people);
        Assert.Equal(people.Distinct(), people);
        Assert.All(connections.SelectMany(LinksOf), l => Assert.Contains(l.GetProperty("parentPersonId").GetGuid(), people));

        await tree.SetMatchStatusAsync(match, Vocabulary.Disproven, ct);
        JsonElement disproven = await tree.KinshipAsync(p, q, ct);
        Assert.Equal("second cousin", Assert.Single(disproven.GetProperty("connections").EnumerateArray()).GetProperty("kin").GetString());
        Assert.Empty(disproven.GetProperty("possibleMatches").EnumerateArray());

        // The couple is read by the man it is recorded for, and given by the one it is shown for.
        Guid wife = await tree.PersonAsync("Wife", "female", ct);
        await tree.MarriageAsync(man, wife, ct);
        await tree.SetMatchStatusAsync(match, null, ct);
        foreach ((Guid person, Guid partner, string kin) in new[] { (father, wife, "wife"), (wife, father, "husband") })
        {
            JsonElement wed = await tree.KinshipAsync(person, partner, ct);
            JsonElement connection = Assert.Single(wed.GetProperty("connections").EnumerateArray());
            Assert.Equal(kin, connection.GetProperty("kin").GetString());
            Assert.Equal([match], IdsOf(connection));
            Assert.Equal(partner, connection.GetProperty("couple").GetProperty("partnerPersonId").GetGuid());
            Assert.Equal([match], IdsOf(connection.GetProperty("couple")));
            Assert.True(connection.GetProperty("couple").GetProperty("unsourced").GetBoolean());
            JsonElement couple = Assert.Single(wed.GetProperty("couples").EnumerateArray());
            Assert.Equal((person, partner), (couple.GetProperty("personId").GetGuid(), couple.GetProperty("partnerPersonId").GetGuid()));
            Assert.Equal(Vocabulary.Spouse, couple.GetProperty("relation").GetString());
            Assert.True(couple.GetProperty("unsourced").GetBoolean());
            Assert.Equal((match, father, man), MatchOf(Assert.Single(wed.GetProperty("possibleMatches").EnumerateArray())));
        }
    }

    [Fact]
    public async Task The_read_crosses_matches_among_children_and_further_up()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using Tree tree = await Tree.CreateAsync(postgres);
        Guid father = await tree.PersonAsync("Father", "male", ct);
        Guid mother = await tree.PersonAsync("Mother", "female", ct);
        Guid hisChild = await tree.PersonAsync("His child", "male", ct);
        Guid herChild = await tree.PersonAsync("Her child", "male", ct);
        Guid grandmother = await tree.PersonAsync("Grandmother", "female", ct);
        Guid herDouble = await tree.PersonAsync("The mother's double", "female", ct);
        await tree.LinksAsync(
            ct, (father, hisChild, Vocabulary.Birth, null), (mother, herChild, Vocabulary.Birth, null), (grandmother, herDouble, Vocabulary.Birth, null));
        Guid ofChildren = await tree.MatchAsync(hisChild, herChild, ct);
        Guid ofMother = await tree.MatchAsync(mother, herDouble, ct);

        JsonElement parents = Assert.Single((await tree.KinshipAsync(father, mother, ct)).GetProperty("connections").EnumerateArray());
        Assert.Equal("co-parent", parents.GetProperty("kin").GetString());
        Assert.Equal([ofChildren], IdsOf(parents));
        Assert.False(parents.GetProperty("couple").GetProperty("unsourced").GetBoolean());
        Assert.Empty(IdsOf(parents.GetProperty("couple")));

        JsonElement answer = await tree.KinshipAsync(hisChild, grandmother, ct);
        JsonElement grandparent = Assert.Single(answer.GetProperty("connections").EnumerateArray());
        Assert.Equal("grandmother", grandparent.GetProperty("kin").GetString());
        Assert.Equal(new[] { ofChildren, ofMother }.Order(), IdsOf(grandparent).Order());
        Assert.Equal([mother, hisChild], StepPeople(grandparent, "toPerson"));
        Assert.Equal(
            new[] { (ofChildren, hisChild, herChild), (ofMother, mother, herDouble) }.Order(),
            answer.GetProperty("possibleMatches").EnumerateArray().Select(MatchOf).Order());
    }

    [Fact]
    public async Task The_read_tells_matches_of_which_one_is_enough_from_those_a_way_needs()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using Tree tree = await Tree.CreateAsync(postgres);
        // A family loaded twice: the child's line stops at the first grandparent, and only the second has a parent.
        Guid child = await tree.PersonAsync("Child", "male", ct);
        Guid parent = await tree.PersonAsync("Parent", "male", ct);
        Guid parentAgain = await tree.PersonAsync("Parent again", "male", ct);
        Guid grandparent = await tree.PersonAsync("Grandparent", "male", ct);
        Guid grandparentAgain = await tree.PersonAsync("Grandparent again", "male", ct);
        Guid top = await tree.PersonAsync("Top", "male", ct);
        await tree.LinksAsync(
            ct,
            (parent, child, Vocabulary.Birth, null), (grandparent, parent, Vocabulary.Birth, null),
            (grandparentAgain, parentAgain, Vocabulary.Birth, null), (top, grandparentAgain, Vocabulary.Birth, null));
        Guid lower = await tree.MatchAsync(parent, parentAgain, ct);
        Guid upper = await tree.MatchAsync(grandparent, grandparentAgain, ct);

        JsonElement answer = await tree.KinshipAsync(child, top, ct);

        JsonElement connection = Assert.Single(answer.GetProperty("connections").EnumerateArray());
        Assert.Equal("great-grandfather", connection.GetProperty("kin").GetString());
        Assert.Equal([lower, upper], IdsOf(connection));
        Assert.Equal([lower, upper], connection.GetProperty("alternativeMatchIds").EnumerateArray().Select(i => i.GetGuid()));
        Assert.Equal([(lower, parent, parentAgain), (upper, grandparent, grandparentAgain)], answer.GetProperty("possibleMatches").EnumerateArray().Select(MatchOf));
    }

    [Fact]
    public async Task Two_people_who_may_be_one_are_not_related_through_their_own_match()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using Tree tree = await Tree.CreateAsync(postgres);
        await tree.MaskLivingFromGuestsAsync(ct);
        Guid woman = await tree.PersonAsync("Woman", "female", ct);
        Guid other = await tree.PersonAsync("Other", "female", ct);
        Guid living = await tree.PersonAsync("Living", "female", ct);
        Guid parent = await tree.PersonAsync("Parent", "male", ct);
        await tree.LinksAsync(ct, (parent, other, Vocabulary.Birth, null));
        foreach (Guid dead in new[] { woman, other, parent })
        {
            HttpResponseMessage died = await WebTestClient.SendJsonAsync(
                tree.Editor, HttpMethod.Post, $"/api/persons/{dead}/facts", new { type = Vocabulary.Death, date = "1900" }, ct);
            Assert.Equal(HttpStatusCode.OK, died.StatusCode);
        }

        Guid match = await tree.MatchAsync(woman, other, ct);

        async Task OnlyMatchAsync(HttpClient reader, Guid person, Guid second, Guid expected)
        {
            JsonElement answer = await tree.KinshipAsync(person, second, ct, reader);
            Assert.Empty(answer.GetProperty("connections").EnumerateArray());
            Assert.Equal((expected, person, second), MatchOf(Assert.Single(answer.GetProperty("possibleMatches").EnumerateArray())));
            Assert.Equal([person, second], answer.GetProperty("people").EnumerateArray().Select(p => p.GetProperty("personId").GetGuid()));
        }

        async Task NoMatchAsync(HttpClient reader, Guid person, Guid second)
        {
            JsonElement answer = await tree.KinshipAsync(person, second, ct, reader);
            Assert.Empty(answer.GetProperty("connections").EnumerateArray());
            Assert.Empty(answer.GetProperty("possibleMatches").EnumerateArray());
        }

        await OnlyMatchAsync(tree.Guest, woman, other, match);
        await OnlyMatchAsync(tree.Guest, other, woman, match);

        // The second open match turns the following of both off, and each is still named.
        Guid withLiving = await tree.MatchAsync(woman, living, ct);
        await OnlyMatchAsync(tree.Editor, woman, other, match);
        await OnlyMatchAsync(tree.Editor, woman, living, withLiving);
        await OnlyMatchAsync(tree.Guest, woman, other, match);
        await NoMatchAsync(tree.Guest, woman, living);

        await tree.SetMatchStatusAsync(match, Vocabulary.Disproven, ct);
        await NoMatchAsync(tree.Editor, woman, other);
        await OnlyMatchAsync(tree.Editor, living, woman, withLiving);
        await NoMatchAsync(tree.Guest, living, woman);
    }

    private static IEnumerable<JsonElement> LinksOf(JsonElement connection) =>
        new[] { "toPerson", "toOther" }
            .SelectMany(side => connection.GetProperty(side).EnumerateArray())
            .SelectMany(step => step.GetProperty("links").EnumerateArray());

    private static Guid[] IdsOf(JsonElement view) => [.. view.GetProperty("possibleMatchIds").EnumerateArray().Select(i => i.GetGuid())];

    private static (Guid Match, Guid Person, Guid Other) MatchOf(JsonElement match) =>
        (match.GetProperty("possibleMatchId").GetGuid(), match.GetProperty("personId").GetGuid(), match.GetProperty("otherPersonId").GetGuid());

    private static Guid[] StepPeople(JsonElement connection, string side) =>
        [.. connection.GetProperty(side).EnumerateArray().Select(s => s.GetProperty("personId").GetGuid())];

    private static async Task RefusedAsync(HttpClient web, string url, HttpStatusCode status, string code, CancellationToken ct)
    {
        HttpResponseMessage response = await web.GetAsync(url, ct);
        Assert.Equal(status, response.StatusCode);
        Assert.Equal(code, (await response.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString());
    }

    // The tree of an instance, which its editor writes and its guest reads, living people in full.
    private sealed class Tree(TestInstance instance) : IAsyncDisposable
    {
        public KapwaApiFactory Factory => instance.Factory;

        public HttpClient Editor => instance.Editor;

        public HttpClient Guest => instance.Guest;

        public static async Task<Tree> CreateAsync(PostgresFixture postgres)
        {
            TestInstance instance = await TestInstance.CreateAsync(postgres);
            await LivingSettings.SetPublicAsync(instance.Admin, LivingSettings.Audience("masked"), TestContext.Current.CancellationToken);
            return new(instance);
        }

        public Task<Guid> PersonAsync(string name, string sex, CancellationToken ct) => instance.PersonAsync(name, sex, ct);

        public Task MarriageAsync(Guid husband, Guid wife, CancellationToken ct) =>
            CoupleFactAsync(Vocabulary.Marriage, "1900", husband, wife, ct);

        public async Task CoupleFactAsync(string type, string date, Guid husband, Guid wife, CancellationToken ct)
        {
            await using AsyncServiceScope scope = Factory.Services.CreateAsyncScope();
            await new TestCreates(scope.ServiceProvider).FactAsync(
                instance.Actor,
                new NewFact(type, [new NewFactParticipant(husband, Vocabulary.Spouse), new NewFactParticipant(wife, Vocabulary.Spouse)], Date: date),
                ct);
        }

        public async Task LinksAsync(CancellationToken ct, params (Guid Parent, Guid Child, string Type, string? Status)[] links)
        {
            await using AsyncServiceScope scope = Factory.Services.CreateAsyncScope();
            await TestWrites.RunAsync(
                scope.ServiceProvider,
                instance.Actor,
                async (writes, token) =>
                {
                    foreach ((Guid parent, Guid child, string type, string? status) in links)
                    {
                        await writes.CreateRelationshipAsync(parent, child, type, status, 0, null, token);
                    }
                },
                ct);
        }

        public Task MaskLivingFromGuestsAsync(CancellationToken ct) => LivingSettings.SetGuestsAsync(instance.Admin, LivingSettings.Audience("masked"), ct);

        public async Task<Guid> MatchAsync(Guid personId, Guid otherPersonId, CancellationToken ct)
        {
            await using AsyncServiceScope scope = Factory.Services.CreateAsyncScope();
            return await new TestCreates(scope.ServiceProvider).PossibleMatchAsync(instance.Actor, new NewPossibleMatch(personId, otherPersonId), ct);
        }

        public async Task SetMatchStatusAsync(Guid possibleMatchId, string? status, CancellationToken ct) =>
            Assert.True((await WebTestClient.SendJsonAsync(Editor, HttpMethod.Put, $"/api/possible-matches/{possibleMatchId}", new { status }, ct)).IsSuccessStatusCode);

        // Read by the guest unless another reader is given.
        public Task<JsonElement> KinshipAsync(Guid personId, Guid otherPersonId, CancellationToken ct, HttpClient? reader = null) =>
            WebTestClient.GetOkAsync(reader ?? Guest, $"/api/persons/{personId}/kinship?to={otherPersonId}", ct);

        public ValueTask DisposeAsync() => instance.DisposeAsync();
    }
}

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
        await using Tree tree = await Tree.CreateAsync(postgres, ct);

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
        await using Tree tree = await Tree.CreateAsync(postgres, ct);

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
        await tree.LinksAsync(ct, (parents.Husband, child, Vocabulary.Birth, null), (parents.Wife, child, Vocabulary.Birth, null));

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
        Assert.Equal(JsonValueKind.Null, couple.GetProperty("child").ValueKind);

        (kin, couple, _) = await OnlyAsync(divorced);
        Assert.Equal("former wife", kin);
        Assert.True(couple.GetProperty("ended").GetBoolean());
        Assert.True(couple.GetProperty("unsourced").GetBoolean());

        (kin, couple, _) = await OnlyAsync(separated);
        Assert.Equal("wife", kin);
        Assert.False(couple.GetProperty("ended").GetBoolean());

        (kin, couple, JsonElement answer) = await OnlyAsync(parents);
        Assert.Equal("child's mother", kin);
        Assert.Equal(Vocabulary.CoParent, couple.GetProperty("relation").GetString());
        Assert.False(couple.GetProperty("unsourced").GetBoolean());
        Assert.Equal(child, couple.GetProperty("child").GetProperty("personId").GetGuid());
        Assert.Equal(2, couple.GetProperty("child").GetProperty("links").GetArrayLength());
        Assert.Contains(answer.GetProperty("people").EnumerateArray(), p => p.GetProperty("personId").GetGuid() == child);
    }

    [Fact]
    public async Task What_only_a_private_citation_backs_is_not_called_unsourced()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using Tree tree = await Tree.CreateAsync(postgres, ct);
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
        Assert.Equal(HttpStatusCode.NotFound, (await tree.Viewer.GetAsync($"/api/citations/{citationId}", ct)).StatusCode);

        JsonElement son = Assert.Single((await tree.KinshipAsync(husband, child, ct)).GetProperty("connections").EnumerateArray());
        Assert.False(son.GetProperty("toOther")[0].GetProperty("links")[0].GetProperty("unsourced").GetBoolean());
        JsonElement spouse = Assert.Single((await tree.KinshipAsync(husband, wife, ct)).GetProperty("connections").EnumerateArray());
        Assert.False(spouse.GetProperty("couple").GetProperty("unsourced").GetBoolean());
    }

    [Fact]
    public async Task The_read_refuses_and_follows_merges()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using Tree tree = await Tree.CreateAsync(postgres, ct);
        Guid parent = await tree.PersonAsync("Parent", "female", ct);
        Guid child = await tree.PersonAsync("Child", "male", ct);
        Guid duplicate = await tree.PersonAsync("Child again", "male", ct);
        await tree.LinksAsync(ct, (parent, child, Vocabulary.Birth, null));

        foreach (string url in new[] { $"/api/persons/{Guid.NewGuid()}/kinship?to={child}", $"/api/persons/{child}/kinship?to={Guid.NewGuid()}" })
        {
            await RefusedAsync(tree.Viewer, url, HttpStatusCode.NotFound, "person_not_found", ct);
        }

        await RefusedAsync(tree.Viewer, $"/api/persons/{child}/kinship?to={child}", HttpStatusCode.BadRequest, "invalid_value", ct);

        JsonElement preview = await WebTestClient.GetOkAsync(tree.Editor, $"/api/persons/{duplicate}/merge-preview?into={child}", ct);
        HttpResponseMessage merged = await WebTestClient.SendJsonAsync(
            tree.Editor,
            HttpMethod.Post,
            $"/api/persons/{duplicate}/merge",
            new { intoPersonId = child, fingerprint = preview.GetProperty("fingerprint").GetString() },
            ct);
        Assert.Equal(HttpStatusCode.NoContent, merged.StatusCode);

        JsonElement answer = await tree.KinshipAsync(parent, duplicate, ct);
        Assert.Equal(child, answer.GetProperty("otherPersonId").GetGuid());
        Assert.Equal("son", Assert.Single(answer.GetProperty("connections").EnumerateArray()).GetProperty("kin").GetString());
        Assert.Equal(child, (await tree.KinshipAsync(duplicate, parent, ct)).GetProperty("personId").GetGuid());
        await RefusedAsync(tree.Viewer, $"/api/persons/{child}/kinship?to={duplicate}", HttpStatusCode.BadRequest, "invalid_value", ct);

        using HttpClient anonymous = WebTestClient.Anonymous(tree.Factory);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync($"/api/persons/{parent}/kinship?to={child}", ct)).StatusCode);
    }

    [Fact]
    public async Task The_read_gives_ten_ways_and_counts_the_rest()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using Tree tree = await Tree.CreateAsync(postgres, ct);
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

    private static Guid[] StepPeople(JsonElement connection, string side) =>
        [.. connection.GetProperty(side).EnumerateArray().Select(s => s.GetProperty("personId").GetGuid())];

    private static async Task RefusedAsync(HttpClient web, string url, HttpStatusCode status, string code, CancellationToken ct)
    {
        HttpResponseMessage response = await web.GetAsync(url, ct);
        Assert.Equal(status, response.StatusCode);
        Assert.Equal(code, (await response.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString());
    }

    // An instance with an editor who writes the tree and a viewer who reads it.
    private sealed class Tree : IAsyncDisposable
    {
        private readonly Actor actor;

        private Tree(KapwaApiFactory factory, Actor actor, HttpClient editor, HttpClient viewer)
        {
            Factory = factory;
            this.actor = actor;
            Editor = editor;
            Viewer = viewer;
        }

        public KapwaApiFactory Factory { get; }

        public HttpClient Editor { get; }

        public HttpClient Viewer { get; }

        public static async Task<Tree> CreateAsync(PostgresFixture postgres, CancellationToken ct)
        {
            KapwaApiFactory factory = new(await postgres.CreateEmptyDatabaseAsync());
            (_, User editor) = await TestTokens.MintAsync(factory, role: UserRole.Editor);
            (_, User viewer) = await TestTokens.MintAsync(factory, role: UserRole.Viewer);
            return new Tree(
                factory,
                new Actor(editor.Id, editor.UserName!, "test"),
                await WebTestClient.SignedInAsync(factory, editor.Id),
                await WebTestClient.SignedInAsync(factory, viewer.Id));
        }

        public async Task<Guid> PersonAsync(string name, string sex, CancellationToken ct)
        {
            await using AsyncServiceScope scope = Factory.Services.CreateAsyncScope();
            return await TestTrees.AddPersonAsync(scope.ServiceProvider, actor, name, sex, ct);
        }

        public Task MarriageAsync(Guid husband, Guid wife, CancellationToken ct) =>
            CoupleFactAsync(Vocabulary.Marriage, "1900", husband, wife, ct);

        public async Task CoupleFactAsync(string type, string date, Guid husband, Guid wife, CancellationToken ct)
        {
            await using AsyncServiceScope scope = Factory.Services.CreateAsyncScope();
            await new TestCreates(scope.ServiceProvider).FactAsync(
                actor,
                new NewFact(type, [new NewFactParticipant(husband, Vocabulary.Spouse), new NewFactParticipant(wife, Vocabulary.Spouse)], Date: date),
                ct);
        }

        public async Task LinksAsync(CancellationToken ct, params (Guid Parent, Guid Child, string Type, string? Status)[] links)
        {
            await using AsyncServiceScope scope = Factory.Services.CreateAsyncScope();
            await TestWrites.RunAsync(
                scope.ServiceProvider,
                actor,
                async (writes, token) =>
                {
                    foreach ((Guid parent, Guid child, string type, string? status) in links)
                    {
                        await writes.CreateRelationshipAsync(parent, child, type, status, 0, null, token);
                    }
                },
                ct);
        }

        public Task<JsonElement> KinshipAsync(Guid personId, Guid otherPersonId, CancellationToken ct) =>
            WebTestClient.GetOkAsync(Viewer, $"/api/persons/{personId}/kinship?to={otherPersonId}", ct);

        public async ValueTask DisposeAsync()
        {
            Editor.Dispose();
            Viewer.Dispose();
            await Factory.DisposeAsync();
        }
    }
}

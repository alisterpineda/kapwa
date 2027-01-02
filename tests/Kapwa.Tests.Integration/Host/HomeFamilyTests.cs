using System.Net;
using System.Text.Json;

using Kapwa.Core.Model;
using Kapwa.Core.Services;
using Kapwa.Tests.Integration.Support;

using Microsoft.Extensions.DependencyInjection;

using Xunit;

using static Kapwa.Tests.Integration.Support.LivingSettings;
using static Kapwa.Tests.Integration.Support.SelfChoice;

namespace Kapwa.Tests.Integration.Host;

public class HomeFamilyTests(PostgresFixture postgres)
{
    private sealed record Tree(Guid Henry, Guid Edith, Guid Walter, Guid Rose, Guid Clara, Guid Mother, Guid Father);

    [Fact]
    public async Task Each_reader_gets_their_own_family_or_the_starting_one()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using TestInstance instance = await TestInstance.CreateAsync(postgres);
        Tree tree = await TreeAsync(instance, ct);
        using HttpClient anonymous = WebTestClient.Anonymous(instance.Factory);
        Assert.Equal(
            HttpStatusCode.NoContent,
            (await WebTestClient.SendJsonAsync(instance.Admin, HttpMethod.Put, "/api/admin/access", new { publicAccess = true }, ct)).StatusCode);
        await SetGuestsAsync(instance.Admin, Audience("masked"), ct);

        foreach (HttpClient web in new[] { instance.Editor, instance.Guest, anonymous })
        {
            JsonElement nothing = await FamilyAsync(web, ct);
            Assert.Equal("none", KindOf(nothing));
            Assert.Equal(JsonValueKind.Null, nothing.GetProperty("own").ValueKind);
            Assert.Equal(JsonValueKind.Null, nothing.GetProperty("starting").ValueKind);
        }

        await StartFromAsync(instance, tree.Henry, ct);
        JsonElement starting = await FamilyAsync(instance.Editor, ct);
        AssertStarting(tree, starting);
        Assert.True(AsksWho(starting));

        Assert.Equal(HttpStatusCode.NoContent, (await ChooseAsync(instance.Editor, tree.Clara, ct)).StatusCode);
        JsonElement own = await FamilyAsync(instance.Editor, ct);
        AssertOwn(tree, own);
        Assert.False(AsksWho(own));

        JsonElement unasked = await FamilyAsync(instance.Guest, ct);
        AssertStarting(tree, unasked);
        Assert.False(AsksWho(unasked));
        Assert.Equal(HttpStatusCode.NoContent, (await ChooseAsync(instance.Guest, tree.Clara, ct)).StatusCode);
        JsonElement masked = await FamilyAsync(instance.Guest, ct);
        AssertStarting(tree, masked);
        Assert.False(AsksWho(masked));

        JsonElement toPublic = await FamilyAsync(anonymous, ct);
        AssertStarting(tree, toPublic);
        Assert.False(AsksWho(toPublic));

        await StartFromAsync(instance, tree.Clara, ct);
        foreach (HttpClient web in new[] { instance.Guest, anonymous })
        {
            JsonElement hidden = await FamilyAsync(web, ct);
            Assert.Equal("none", KindOf(hidden));
            Assert.Equal(JsonValueKind.Null, hidden.GetProperty("surname").ValueKind);
            Assert.False(AsksWho(hidden));
        }

        // With nobody masked, the guest's own family shows, and one who has not chosen is asked.
        await SetGuestsAsync(instance.Admin, Audience("visible"), ct);
        AssertOwn(tree, await FamilyAsync(instance.Guest, ct));
        await StartFromAsync(instance, null, ct);
        AssertOwn(tree, await FamilyAsync(instance.Guest, ct));
        JsonElement toAdmin = await FamilyAsync(instance.Admin, ct);
        Assert.Equal("none", KindOf(toAdmin));
        Assert.True(AsksWho(toAdmin));
    }

    [Fact]
    public async Task The_question_ends_once_answered_or_closed_and_a_shared_password_answers_from_its_browser()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using TestInstance instance = await TestInstance.CreateAsync(postgres);
        TestDb testDb = new(instance.ConnectionString);
        Tree tree = await TreeAsync(instance, ct);
        await StartFromAsync(instance, tree.Henry, ct);
        await SetGuestsAsync(instance.Admin, Audience("visible"), ct);

        HttpResponseMessage forged = await WebTestClient.SendAsync(
            instance.Editor, HttpMethod.Post, "/api/preferences/self/close-home-card", null, withToken: false, ct);
        Assert.Equal(HttpStatusCode.BadRequest, forged.StatusCode);
        Assert.True(AsksWho(await FamilyAsync(instance.Editor, ct)));

        Assert.Equal(HttpStatusCode.NoContent, (await CloseAsync(instance.Editor, ct)).StatusCode);
        using HttpClient elsewhere = await ElsewhereAsync(instance, instance.Editor, ct);
        foreach (HttpClient web in new[] { instance.Editor, elsewhere })
        {
            JsonElement closed = await FamilyAsync(web, ct);
            AssertStarting(tree, closed);
            Assert.False(AsksWho(closed));
        }

        Assert.True(AsksWho(await FamilyAsync(instance.Guest, ct)));
        Assert.Equal(HttpStatusCode.NoContent, (await ChooseAsync(instance.Guest, null, ct)).StatusCode);
        using HttpClient guestElsewhere = await ElsewhereAsync(instance, instance.Guest, ct);
        Assert.False(AsksWho(await FamilyAsync(guestElsewhere, ct)));

        // A choice stored before the question could be closed is an answer, also once the person is deleted or it was cleared.
        Guid deleted = await instance.PersonAsync("Ana Cruz", "female", ct);
        Assert.Equal(
            HttpStatusCode.NoContent,
            (await WebTestClient.SendJsonAsync(instance.Editor, HttpMethod.Delete, $"/api/persons/{deleted}", null, ct)).StatusCode);
        foreach (Guid? stored in new Guid?[] { deleted, null })
        {
            (_, User user) = await TestTokens.MintAsync(instance.Factory, role: UserRole.Editor);
            using HttpClient earlier = await WebTestClient.SignedInAsync(instance.Factory, user.Id);
            Assert.True(AsksWho(await FamilyAsync(earlier, ct)));
            await testDb.ExecuteAsync(
                """INSERT INTO "UserPreferences" ("UserId", "Key", "Value") VALUES (@id, 'self', @value::jsonb)""",
                ct,
                ("id", user.Id),
                ("value", JsonSerializer.Serialize(new { personId = stored })));
            JsonElement answered = await FamilyAsync(earlier, ct);
            AssertStarting(tree, answered);
            Assert.False(AsksWho(answered));
        }

        using HttpClient relative = await SharedPasswords.SignedInAsync(instance, "viewer", ct);
        long rows = await testDb.CountAsync("""SELECT count(*) FROM "UserPreferences" """, ct);
        foreach (string sent in new[] { "", "?personId=nonsense", $"?personId={deleted}" })
        {
            JsonElement unknown = await FamilyAsync(relative, ct, sent);
            AssertStarting(tree, unknown);
            Assert.True(AsksWho(unknown));
        }

        JsonElement own = await FamilyAsync(relative, ct, $"?personId={tree.Clara}");
        AssertOwn(tree, own);
        Assert.False(AsksWho(own));
        Assert.Equal(HttpStatusCode.Forbidden, (await CloseAsync(relative, ct)).StatusCode);
        Assert.Equal(rows, await testDb.CountAsync("""SELECT count(*) FROM "UserPreferences" """, ct));

        // An account's own person is the one stored, whatever it sends.
        AssertStarting(tree, await FamilyAsync(instance.Editor, ct, $"?personId={tree.Clara}"));
    }

    [Fact]
    public async Task A_person_set_by_an_admin_answers_the_question()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using TestInstance instance = await TestInstance.CreateAsync(postgres);
        Tree tree = await TreeAsync(instance, ct);
        await StartFromAsync(instance, tree.Henry, ct);
        Guid editor = await UserIdAsync(instance.Editor, ct);
        Assert.True(AsksWho(await FamilyAsync(instance.Editor, ct)));

        Assert.Equal(HttpStatusCode.NoContent, (await SetPersonOfAsync(instance.Admin, editor, tree.Clara, ct)).StatusCode);
        JsonElement own = await FamilyAsync(instance.Editor, ct);
        AssertOwn(tree, own);
        Assert.False(AsksWho(own));

        Assert.Equal(HttpStatusCode.NoContent, (await SetPersonOfAsync(instance.Admin, editor, null, ct)).StatusCode);
        JsonElement cleared = await FamilyAsync(instance.Editor, ct);
        AssertStarting(tree, cleared);
        Assert.False(AsksWho(cleared));
    }

    // Henry and Edith, long dead, with a child and a grandchild, and Clara, who is living, with her two parents.
    private static async Task<Tree> TreeAsync(TestInstance instance, CancellationToken ct)
    {
        await using AsyncServiceScope scope = instance.Factory.Services.CreateAsyncScope();
        TestCreates creates = new(scope.ServiceProvider);

        async Task<Guid> Person(string given, string surname, string sex) =>
            (await creates.PersonAsync(
                instance.Actor,
                new NewPerson($"{given} {surname}", sex, [new NewNamePart("given", given), new NewNamePart("surname", surname)]),
                ct)).PersonId;
        Task Fact(string type, string date, params NewFactParticipant[] people) =>
            creates.FactAsync(instance.Actor, new NewFact(type, people, Date: date), ct);
        Task Child(Guid parent, Guid child) => creates.RelationshipAsync(instance.Actor, new NewRelationship(parent, child), ct);

        Tree tree = new(
            await Person("Henry", "Venthorpe", "male"),
            await Person("Edith", "Pell", "female"),
            await Person("Walter", "Venthorpe", "male"),
            await Person("Rose", "Venthorpe", "female"),
            await Person("Clara", "Whitfield", "female"),
            await Person("Amina", "Diallo", "female"),
            await Person("John", "Whitfield", "male"));
        await Fact("death", "1931", new NewFactParticipant(tree.Henry, "subject"));
        await Fact("death", "1940", new NewFactParticipant(tree.Edith, "subject"));
        await Fact("marriage", "1896", new NewFactParticipant(tree.Henry, "spouse"), new NewFactParticipant(tree.Edith, "spouse"));
        await Fact("birth", "1990", new NewFactParticipant(tree.Clara, "child"));
        await Child(tree.Henry, tree.Walter);
        await Child(tree.Edith, tree.Walter);
        await Child(tree.Walter, tree.Rose);
        await Child(tree.Mother, tree.Clara);
        await Child(tree.Father, tree.Clara);
        return tree;
    }

    private static void AssertStarting(Tree tree, JsonElement family)
    {
        Assert.Equal("starting", KindOf(family));
        Assert.Equal("Venthorpe", family.GetProperty("surname").GetString());
        Assert.Equal(JsonValueKind.Null, family.GetProperty("own").ValueKind);
        JsonElement root = family.GetProperty("starting").GetProperty("root");
        Assert.Equal(tree.Henry, IdOf(root.GetProperty("person")));
        JsonElement couple = Assert.Single(root.GetProperty("families").EnumerateArray());
        Assert.Equal(tree.Edith, IdOf(Assert.Single(couple.GetProperty("coParents").EnumerateArray())));
        JsonElement child = Assert.Single(couple.GetProperty("children").EnumerateArray());
        Assert.Equal(tree.Walter, IdOf(child.GetProperty("person")));
        JsonElement grandchild = Assert.Single(
            Assert.Single(child.GetProperty("families").EnumerateArray()).GetProperty("children").EnumerateArray());
        Assert.Equal(tree.Rose, IdOf(grandchild.GetProperty("person")));
    }

    private static void AssertOwn(Tree tree, JsonElement family)
    {
        Assert.Equal("own", KindOf(family));
        Assert.Equal(JsonValueKind.Null, family.GetProperty("surname").ValueKind);
        Assert.Equal(JsonValueKind.Null, family.GetProperty("starting").ValueKind);
        Assert.Equal(
            [tree.Clara, tree.Father, tree.Mother], family.GetProperty("own").GetProperty("slots").EnumerateArray().Select(IdOf));
    }

    private static Guid IdOf(JsonElement person) => person.GetProperty("personId").GetGuid();

    private static string? KindOf(JsonElement family) => family.GetProperty("kind").GetString();

    private static bool AsksWho(JsonElement family) => family.GetProperty("asksWho").GetBoolean();

    private static Task<JsonElement> FamilyAsync(HttpClient web, CancellationToken ct, string query = "") =>
        WebTestClient.GetOkAsync(web, "/api/home/family" + query, ct);

    private static async Task StartFromAsync(TestInstance instance, Guid? personId, CancellationToken ct) =>
        Assert.Equal(
            HttpStatusCode.NoContent,
            (await WebTestClient.SendJsonAsync(instance.Admin, HttpMethod.Put, "/api/admin/home", new { personId }, ct)).StatusCode);

    private static Task<HttpResponseMessage> CloseAsync(HttpClient web, CancellationToken ct) =>
        WebTestClient.SendJsonAsync(web, HttpMethod.Post, "/api/preferences/self/close-home-card", null, ct);

    // Another client signed in as the same user.
    private static async Task<HttpClient> ElsewhereAsync(TestInstance instance, HttpClient web, CancellationToken ct) =>
        await WebTestClient.SignedInAsync(instance.Factory, await UserIdAsync(web, ct));
}

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

using Kapwa.Core;
using Kapwa.Core.Model;
using Kapwa.Core.Reads;
using Kapwa.Core.Services;
using Kapwa.Core.Writes;

using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Kapwa.Tests.Integration.Host;

public class DescendantsTests(PostgresFixture postgres)
{
    [Fact]
    public async Task Children_are_grouped_by_couple_then_other_parents_then_unrecorded_and_ordered_by_birth()
    {
        TestDatabase database = await postgres.CreateMigratedDatabaseAsync();
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using ServiceProvider provider = TestServices.Build(database.ConnectionString);
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        IServiceProvider services = scope.ServiceProvider;
        Actor actor = await TestActors.CreateAsync(services, $"owner-{Guid.NewGuid():N}", ct);
        Guid root = await TestTrees.AddPersonAsync(services, actor, "Root", "male", ct);
        Guid first = await TestTrees.AddPersonAsync(services, actor, "First Wife", "female", ct);
        Guid second = await TestTrees.AddPersonAsync(services, actor, "Second Wife", "female", ct);
        Guid other = await TestTrees.AddPersonAsync(services, actor, "Other Mother", "female", ct);
        Guid a = await TestTrees.AddPersonAsync(services, actor, "A", "male", ct);
        Guid b = await TestTrees.AddPersonAsync(services, actor, "B", "female", ct);
        Guid c = await TestTrees.AddPersonAsync(services, actor, "C", "male", ct);
        Guid d = await TestTrees.AddPersonAsync(services, actor, "D", "female", ct);
        Guid step = await TestTrees.AddPersonAsync(services, actor, "Step", "male", ct);
        Guid foster = await TestTrees.AddPersonAsync(services, actor, "Foster", "male", ct);
        Guid disproven = await TestTrees.AddPersonAsync(services, actor, "Disproven", "male", ct);
        Guid grandchild = await TestTrees.AddPersonAsync(services, actor, "Grandchild", "male", ct);

        // The later marriage is written first, so only its date puts it second.
        await FactAsync(services, actor, ct, Vocabulary.Marriage, "1910", (root, Vocabulary.Spouse), (second, Vocabulary.Spouse));
        await FactAsync(services, actor, ct, Vocabulary.Marriage, "1900", (root, Vocabulary.Spouse), (first, Vocabulary.Spouse));
        await FactAsync(services, actor, ct, Vocabulary.Birth, "1905", (a, Vocabulary.Child));
        await FactAsync(services, actor, ct, Vocabulary.Birth, "1902", (b, Vocabulary.Child));
        await FactAsync(services, actor, ct, Vocabulary.Birth, "1901", (d, Vocabulary.Child));
        await LinkAsync(
            services, actor, ct,
            (root, a, null, Vocabulary.Birth), (first, a, null, Vocabulary.Birth),
            (root, b, null, Vocabulary.Birth), (other, b, null, Vocabulary.Birth),
            (root, c, null, Vocabulary.Adopted),
            (root, d, "challenged", Vocabulary.Unknown),
            (root, step, null, "step"),
            (root, foster, null, "foster"),
            (root, disproven, "disproven", Vocabulary.Birth),
            (a, grandchild, null, Vocabulary.Birth));

        DescendantsView? view = await services.GetRequiredService<DescendantsService>().GetAsync(actor, root, 1, ct);

        Assert.NotNull(view);
        Assert.Equal(root, view.RootPersonId);
        Assert.Equal(root, view.Root.Person.PersonId);
        Assert.False(view.Root.ChildrenBeyond);
        Assert.Equal(
            [
                ("couple", "First Wife", "A"),
                ("couple", "Second Wife", ""),
                ("coParents", "Other Mother", "B"),
                ("unrecorded", "", "D,C"),
            ],
            view.Root.Families.Select(f => (
                f.Kind,
                string.Join(',', f.CoParents.Select(p => p.Untrusted.NameAsWritten)),
                string.Join(',', f.Children.Select(ch => ch.Person.Untrusted.NameAsWritten)))).ToArray());

        DescendantView childA = view.Root.Families[0].Children.Single();
        Assert.True(childA.ChildrenBeyond);
        Assert.Empty(childA.Families);
        Assert.False(view.Root.Families[2].Children.Single().ChildrenBeyond);
        Assert.Equal("1905", childA.Person.Life?.Birth?.Normalized);
    }

    [Fact]
    public async Task The_walk_goes_as_many_generations_down_as_asked_and_flags_the_last()
    {
        TestDatabase database = await postgres.CreateMigratedDatabaseAsync();
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using ServiceProvider provider = TestServices.Build(database.ConnectionString);
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        IServiceProvider services = scope.ServiceProvider;
        Actor actor = await TestActors.CreateAsync(services, $"owner-{Guid.NewGuid():N}", ct);
        Guid g1 = await TestTrees.AddPersonAsync(services, actor, "G1", "male", ct);
        Guid g2 = await TestTrees.AddPersonAsync(services, actor, "G2", "male", ct);
        Guid g3 = await TestTrees.AddPersonAsync(services, actor, "G3", "male", ct);
        Guid g4 = await TestTrees.AddPersonAsync(services, actor, "G4", "male", ct);
        await LinkAsync(services, actor, ct, (g1, g2, null, Vocabulary.Birth), (g2, g3, null, Vocabulary.Birth), (g3, g4, null, Vocabulary.Birth));
        DescendantsService descendants = services.GetRequiredService<DescendantsService>();

        DescendantsView? two = await descendants.GetAsync(actor, g1, 2, ct);

        Assert.NotNull(two);
        DescendantView second = two.Root.Families.Single().Children.Single();
        Assert.Equal("G2", second.Person.Untrusted.NameAsWritten);
        Assert.False(second.ChildrenBeyond);
        DescendantView third = second.Families.Single().Children.Single();
        Assert.Equal("G3", third.Person.Untrusted.NameAsWritten);
        Assert.Empty(third.Families);
        Assert.True(third.ChildrenBeyond);

        DescendantView last = (await descendants.GetAsync(actor, g3, 1, ct))!.Root.Families.Single().Children.Single();
        Assert.Equal("G4", last.Person.Untrusted.NameAsWritten);
        Assert.False(last.ChildrenBeyond);

        Assert.Null(await descendants.GetAsync(actor, Guid.NewGuid(), 1, ct));
        Assert.Equal("invalid_generations", (await Assert.ThrowsAsync<WriteRejectedException>(() => descendants.GetAsync(actor, g1, 0, ct))).Code);
        Assert.Equal("invalid_generations", (await Assert.ThrowsAsync<WriteRejectedException>(() => descendants.GetAsync(actor, g1, DescendantsService.MaxGenerations + 1, ct))).Code);
    }

    [Fact]
    public async Task A_married_descendant_with_no_children_keeps_the_marriage_above_the_last_generation()
    {
        TestDatabase database = await postgres.CreateMigratedDatabaseAsync();
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using ServiceProvider provider = TestServices.Build(database.ConnectionString);
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        IServiceProvider services = scope.ServiceProvider;
        Actor actor = await TestActors.CreateAsync(services, $"owner-{Guid.NewGuid():N}", ct);
        Guid root = await TestTrees.AddPersonAsync(services, actor, "Root", "male", ct);
        Guid child = await TestTrees.AddPersonAsync(services, actor, "Child", "male", ct);
        Guid wife = await TestTrees.AddPersonAsync(services, actor, "Wife", "female", ct);
        await LinkAsync(services, actor, ct, (root, child, null, Vocabulary.Birth));
        await FactAsync(services, actor, ct, Vocabulary.Marriage, null, (child, Vocabulary.Spouse), (wife, Vocabulary.Spouse));

        DescendantsView? view = await services.GetRequiredService<DescendantsService>().GetAsync(actor, root, 2, ct);

        DescendantView married = view!.Root.Families.Single().Children.Single();
        DescentFamilyView marriage = Assert.Single(married.Families);
        Assert.Equal(DescendantsService.CoupleFamily, marriage.Kind);
        Assert.Equal("Wife", Assert.Single(marriage.CoParents).Untrusted.NameAsWritten);
        Assert.Empty(marriage.Children);
        Assert.False(married.ChildrenBeyond);
    }

    [Fact]
    public async Task A_partnership_and_a_divorced_marriage_are_couple_families_with_their_marks_and_an_engagement_is_none()
    {
        TestDatabase database = await postgres.CreateMigratedDatabaseAsync();
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using ServiceProvider provider = TestServices.Build(database.ConnectionString);
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        IServiceProvider services = scope.ServiceProvider;
        Actor actor = await TestActors.CreateAsync(services, $"owner-{Guid.NewGuid():N}", ct);
        Guid root = await TestTrees.AddPersonAsync(services, actor, "Root", "male", ct);
        Guid wife = await TestTrees.AddPersonAsync(services, actor, "Wife", "female", ct);
        Guid partner = await TestTrees.AddPersonAsync(services, actor, "Partner", "female", ct);
        Guid fiancee = await TestTrees.AddPersonAsync(services, actor, "Fiancee", "female", ct);
        Guid child = await TestTrees.AddPersonAsync(services, actor, "Child", "male", ct);

        await FactAsync(services, actor, ct, Vocabulary.Engagement, "1912", (root, Vocabulary.Partner), (fiancee, Vocabulary.Partner));
        await FactAsync(services, actor, ct, Vocabulary.Divorce, "1930", (root, Vocabulary.Spouse), (wife, Vocabulary.Spouse));
        await FactAsync(services, actor, ct, Vocabulary.Marriage, "1914", (root, Vocabulary.Spouse), (wife, Vocabulary.Spouse));
        await FactAsync(services, actor, ct, Vocabulary.Partnership, "1935", (root, Vocabulary.Partner), (partner, Vocabulary.Partner));
        await LinkAsync(services, actor, ct, (root, child, null, Vocabulary.Birth), (wife, child, null, Vocabulary.Birth));

        DescendantsView? view = await services.GetRequiredService<DescendantsService>().GetAsync(actor, root, 1, ct);

        Assert.NotNull(view);
        Assert.Equal(
            [
                ("couple", "Wife", "spouse", "marriage,divorce", "Child"),
                ("couple", "Partner", "partner", "partnership", ""),
            ],
            view.Root.Families.Select(f => (
                f.Kind,
                string.Join(',', f.CoParents.Select(p => p.Untrusted.NameAsWritten)),
                f.Couple?.Relation,
                string.Join(',', f.Couple?.Marks.Select(m => m.Type) ?? []),
                string.Join(',', f.Children.Select(ch => ch.Person.Untrusted.NameAsWritten)))).ToArray());
        Assert.Equal(["1914", "1930"], view.Root.Families[0].Couple!.Marks.Select(m => m.Date?.Normalized).ToArray());
    }

    [Fact]
    public async Task Children_shared_with_a_spouse_married_twice_hang_under_the_latest_couple()
    {
        TestDatabase database = await postgres.CreateMigratedDatabaseAsync();
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using ServiceProvider provider = TestServices.Build(database.ConnectionString);
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        IServiceProvider services = scope.ServiceProvider;
        Actor actor = await TestActors.CreateAsync(services, $"owner-{Guid.NewGuid():N}", ct);
        Guid root = await TestTrees.AddPersonAsync(services, actor, "Root", "male", ct);
        Guid wife = await TestTrees.AddPersonAsync(services, actor, "Wife", "female", ct);
        Guid child = await TestTrees.AddPersonAsync(services, actor, "Child", "male", ct);

        await FactAsync(services, actor, ct, Vocabulary.Marriage, "1914", (root, Vocabulary.Spouse), (wife, Vocabulary.Spouse));
        await FactAsync(services, actor, ct, Vocabulary.Divorce, "1920", (root, Vocabulary.Spouse), (wife, Vocabulary.Spouse));
        await FactAsync(services, actor, ct, Vocabulary.Marriage, "1925", (root, Vocabulary.Spouse), (wife, Vocabulary.Spouse));
        await LinkAsync(services, actor, ct, (root, child, null, Vocabulary.Birth), (wife, child, null, Vocabulary.Birth));

        DescendantsView? view = await services.GetRequiredService<DescendantsService>().GetAsync(actor, root, 1, ct);

        Assert.NotNull(view);
        Assert.Equal(
            [("marriage,divorce", ""), ("marriage", "Child")],
            view.Root.Families.Select(f => (
                string.Join(',', f.Couple?.Marks.Select(m => m.Type) ?? []),
                string.Join(',', f.Children.Select(ch => ch.Person.Untrusted.NameAsWritten)))).ToArray());
    }

    [Fact]
    public async Task The_descendants_endpoint_serves_any_signed_in_user()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User owner) = await TestTokens.MintAsync(factory, userName: null);
        (_, User stranger) = await TestTokens.MintAsync(factory);
        Guid parent;
        using (IServiceScope scope = factory.Services.CreateScope())
        {
            Actor actor = await TestActors.ForUserAsync(scope.ServiceProvider, owner.UserName!, ct);
            parent = await TestTrees.AddPersonAsync(scope.ServiceProvider, actor, "Ana", "female", ct);
            Guid ben = await TestTrees.AddPersonAsync(scope.ServiceProvider, actor, "Ben", "male", ct);
            await LinkAsync(scope.ServiceProvider, actor, ct, (parent, ben, null, Vocabulary.Birth));
        }

        using HttpClient web = await WebTestClient.SignedInAsync(factory, owner.Id);
        JsonElement body = await WebTestClient.GetOkAsync(web, $"/api/persons/{parent}/descendants", ct);
        Assert.Equal(parent, body.GetProperty("rootPersonId").GetGuid());
        JsonElement family = Assert.Single(body.GetProperty("root").GetProperty("families").EnumerateArray());
        Assert.Equal("unrecorded", family.GetProperty("kind").GetString());
        JsonElement child = Assert.Single(family.GetProperty("children").EnumerateArray());
        Assert.Equal("Ben", child.GetProperty("person").GetProperty("untrusted").GetProperty("nameAsWritten").GetString());
        Assert.False(child.GetProperty("childrenBeyond").GetBoolean());

        HttpResponseMessage missing = await web.GetAsync($"/api/persons/{Guid.NewGuid()}/descendants", ct);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        HttpResponseMessage tooDeep = await web.GetAsync($"/api/persons/{parent}/descendants?generations=9", ct);
        Assert.Equal(HttpStatusCode.BadRequest, tooDeep.StatusCode);
        Assert.Equal("invalid_generations", (await tooDeep.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString());

        using HttpClient otherUser = await WebTestClient.SignedInAsync(factory, stranger.Id);
        Assert.Equal(parent, (await WebTestClient.GetOkAsync(otherUser, $"/api/persons/{parent}/descendants", ct)).GetProperty("rootPersonId").GetGuid());

        using HttpClient anonymous = WebTestClient.Anonymous(factory);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync($"/api/persons/{parent}/descendants", ct)).StatusCode);
    }

    private static async Task FactAsync(IServiceProvider services, Actor actor, CancellationToken ct, string type, string? date, params (Guid Person, string Role)[] participants)
    {
        await TestWrites.RunAsync(
            services,
            actor,
            async (writes, token) =>
            {
                Guid fact = await writes.CreateFactAsync(type, null, null, date, null, 0, null, token);
                foreach ((Guid person, string role) in participants)
                {
                    await writes.CreateFactParticipantAsync(fact, person, role, null, token);
                }
            },
            ct);
    }

    private static async Task LinkAsync(IServiceProvider services, Actor actor, CancellationToken ct, params (Guid Parent, Guid Child, string? Status, string Type)[] links)
    {
        await TestWrites.RunAsync(
            services,
            actor,
            async (writes, token) =>
            {
                for (int i = 0; i < links.Length; i++)
                {
                    await writes.CreateRelationshipAsync(links[i].Parent, links[i].Child, links[i].Type, links[i].Status, i, null, token);
                }
            },
            ct);
    }
}

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

using Kapwa.Core;
using Kapwa.Core.Model;
using Kapwa.Core.Reads;
using Kapwa.Core.Services;
using Kapwa.Core.Writes;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using ModelContextProtocol.Client;

using Xunit;

namespace Kapwa.Tests.Integration.Host;

public class PedigreeTests(PostgresFixture postgres)
{
    [Fact]
    public async Task The_pedigree_stops_at_the_great_grandparents_and_numbers_each_ancestor()
    {
        TestDatabase database = await postgres.CreateMigratedDatabaseAsync();
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using ServiceProvider provider = TestServices.Build(database.ConnectionString);
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        Actor actor = await TestActors.CreateAsync(scope.ServiceProvider, $"owner-{Guid.NewGuid():N}", ct);
        Guid g1 = await TestTrees.AddPersonAsync(scope.ServiceProvider, actor, "G1", "male", ct);
        Guid g2 = await TestTrees.AddPersonAsync(scope.ServiceProvider, actor, "G2", "male", ct);
        Guid g3 = await TestTrees.AddPersonAsync(scope.ServiceProvider, actor, "G3", "male", ct);
        Guid g4 = await TestTrees.AddPersonAsync(scope.ServiceProvider, actor, "G4", "male", ct);
        Guid g5 = await TestTrees.AddPersonAsync(scope.ServiceProvider, actor, "G5", "male", ct);
        Guid m = await TestTrees.AddPersonAsync(scope.ServiceProvider, actor, "M", "female", ct);
        Guid mm = await TestTrees.AddPersonAsync(scope.ServiceProvider, actor, "MM", "female", ct);
        await LinkAsync(scope.ServiceProvider, actor, ct, (g2, g1, 0, null, Vocabulary.Birth), (m, g1, 0, null, Vocabulary.Birth), (g3, g2, 0, null, Vocabulary.Birth), (g4, g3, 0, null, Vocabulary.Birth), (g5, g4, 0, null, Vocabulary.Birth), (mm, m, 0, null, Vocabulary.Birth));

        PedigreeView? view = await scope.ServiceProvider.GetRequiredService<PedigreeService>().GetAsync(actor, g1, PedigreeService.DefaultGenerations, ct);

        Assert.NotNull(view);
        Assert.Equal(g1, view.RootPersonId);
        Assert.Equal(
            [(1, "G1"), (2, "G2"), (3, "M"), (4, "G3"), (7, "MM"), (8, "G4")],
            view.Slots.Select(s => (s.Number, s.Untrusted.NameAsWritten!)).ToArray());
        Assert.Equal("male", view.Slots[0].Sex);
        Assert.Equal("female", view.Slots[2].Sex);
        Assert.All(view.Slots, s => Assert.Equal(0, s.MoreParents));
    }

    [Fact]
    public async Task A_shorter_pedigree_flags_the_last_generation_that_has_parents_to_draw()
    {
        TestDatabase database = await postgres.CreateMigratedDatabaseAsync();
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using ServiceProvider provider = TestServices.Build(database.ConnectionString);
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        IServiceProvider services = scope.ServiceProvider;
        Actor actor = await TestActors.CreateAsync(services, $"owner-{Guid.NewGuid():N}", ct);
        Guid root = await TestTrees.AddPersonAsync(services, actor, "Root", "male", ct);
        Guid father = await TestTrees.AddPersonAsync(services, actor, "Father", "male", ct);
        Guid mother = await TestTrees.AddPersonAsync(services, actor, "Mother", "female", ct);
        Guid grandfather = await TestTrees.AddPersonAsync(services, actor, "Grandfather", "male", ct);
        Guid stepGrandmother = await TestTrees.AddPersonAsync(services, actor, "Step Grandmother", "female", ct);
        await LinkAsync(
            services, actor, ct,
            (father, root, 0, null, Vocabulary.Birth), (mother, root, 0, null, Vocabulary.Birth),
            (grandfather, father, 0, null, Vocabulary.Birth), (stepGrandmother, mother, 0, null, "step"));
        PedigreeService pedigree = services.GetRequiredService<PedigreeService>();

        PedigreeView? two = await pedigree.GetAsync(actor, root, 2, ct);

        Assert.NotNull(two);
        Assert.Equal([(1L, false), (2L, true), (3L, false)], two.Slots.Select(s => (s.Number, s.ParentsBeyond)).ToArray());
        Assert.Equal(1, two.Slots.Single(s => s.Number == 3).MoreParents);

        PedigreeView? one = await pedigree.GetAsync(actor, root, 1, ct);
        Assert.True(Assert.Single(one!.Slots).ParentsBeyond);
        Assert.All((await pedigree.GetAsync(actor, root, PedigreeService.DefaultGenerations, ct))!.Slots, s => Assert.False(s.ParentsBeyond));

        Assert.Equal("invalid_generations", (await Assert.ThrowsAsync<WriteRejectedException>(() => pedigree.GetAsync(actor, root, 0, ct))).Code);
        Assert.Equal("invalid_generations", (await Assert.ThrowsAsync<WriteRejectedException>(() => pedigree.GetAsync(actor, root, PedigreeService.MaxGenerations + 1, ct))).Code);
    }

    [Fact]
    public async Task Parents_are_chosen_by_status_order_and_sex()
    {
        TestDatabase database = await postgres.CreateMigratedDatabaseAsync();
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using ServiceProvider provider = TestServices.Build(database.ConnectionString);
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        Actor actor = await TestActors.CreateAsync(scope.ServiceProvider, $"owner-{Guid.NewGuid():N}", ct);
        IServiceProvider services = scope.ServiceProvider;
        Guid child = await TestTrees.AddPersonAsync(services, actor, "Child", "female", ct);
        Guid d = await TestTrees.AddPersonAsync(services, actor, "D", "male", ct);
        Guid f0 = await TestTrees.AddPersonAsync(services, actor, "F0", "male", ct);
        Guid f1 = await TestTrees.AddPersonAsync(services, actor, "F1", "male", ct);
        Guid u = await TestTrees.AddPersonAsync(services, actor, "U", "unknown", ct);
        Guid w = await TestTrees.AddPersonAsync(services, actor, "W", "female", ct);
        Guid second = await TestTrees.AddPersonAsync(services, actor, "Second", "female", ct);
        Guid third = await TestTrees.AddPersonAsync(services, actor, "Third", "female", ct);

        await LinkAsync(
            services, actor, ct,
            (d, child, 0, "disproven", Vocabulary.Birth), (f0, child, 1, null, Vocabulary.Birth), (f1, child, 2, null, Vocabulary.Birth), (u, child, 3, null, Vocabulary.Birth), (w, child, 4, null, Vocabulary.Birth),
            (u, second, 0, null, Vocabulary.Birth), (f0, second, 1, null, Vocabulary.Birth),
            (w, third, 0, null, Vocabulary.Birth));
        PedigreeService pedigree = services.GetRequiredService<PedigreeService>();
        PedigreeView first = (await pedigree.GetAsync(actor, child, PedigreeService.DefaultGenerations, ct))!;
        Assert.Equal(
            [(1, "Child"), (2, "F0"), (3, "W")],
            first.Slots.Select(s => (s.Number, s.Untrusted.NameAsWritten!)).ToArray());
        Assert.Equal(2, first.Slots[0].MoreParents);

        PedigreeView other = (await pedigree.GetAsync(actor, second, PedigreeService.DefaultGenerations, ct))!;
        Assert.Equal(
            [(1, "Second"), (2, "F0"), (3, "U")],
            other.Slots.Select(s => (s.Number, s.Untrusted.NameAsWritten!)).ToArray());

        PedigreeView only = (await pedigree.GetAsync(actor, third, PedigreeService.DefaultGenerations, ct))!;
        Assert.Equal(
            [(1, "Third"), (3, "W")],
            only.Slots.Select(s => (s.Number, s.Untrusted.NameAsWritten!)).ToArray());
    }

    [Fact]
    public async Task A_parent_related_twice_to_a_child_is_one_parent()
    {
        TestDatabase database = await postgres.CreateMigratedDatabaseAsync();
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using ServiceProvider provider = TestServices.Build(database.ConnectionString);
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        IServiceProvider services = scope.ServiceProvider;
        Actor actor = await TestActors.CreateAsync(services, $"owner-{Guid.NewGuid():N}", ct);
        Guid child = await TestTrees.AddPersonAsync(services, actor, "Child", "female", ct);
        Guid u = await TestTrees.AddPersonAsync(services, actor, "U", "unknown", ct);
        Guid other = await TestTrees.AddPersonAsync(services, actor, "Other", "female", ct);
        Guid f = await TestTrees.AddPersonAsync(services, actor, "F", "male", ct);
        await LinkAsync(
            services, actor, ct,
            (u, child, 0, null, Vocabulary.Birth), (u, child, 1, null, Vocabulary.Birth),
            (f, other, 0, null, Vocabulary.Birth), (f, other, 1, "challenged", Vocabulary.Birth));

        PedigreeService pedigree = services.GetRequiredService<PedigreeService>();
        PedigreeView first = (await pedigree.GetAsync(actor, child, PedigreeService.DefaultGenerations, ct))!;
        Assert.Equal(
            [(1, "Child"), (2, "U")],
            first.Slots.Select(s => (s.Number, s.Untrusted.NameAsWritten!)).ToArray());
        Assert.Equal(0, first.Slots[0].MoreParents);

        PedigreeView second = (await pedigree.GetAsync(actor, other, PedigreeService.DefaultGenerations, ct))!;
        Assert.Equal(
            [(1, "Other"), (2, "F")],
            second.Slots.Select(s => (s.Number, s.Untrusted.NameAsWritten!)).ToArray());
        Assert.Equal(0, second.Slots[0].MoreParents);
    }

    [Fact]
    public async Task Parents_are_drawn_by_type_before_order_and_step_foster_and_guardian_parents_never()
    {
        TestDatabase database = await postgres.CreateMigratedDatabaseAsync();
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using ServiceProvider provider = TestServices.Build(database.ConnectionString);
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        IServiceProvider services = scope.ServiceProvider;
        Actor actor = await TestActors.CreateAsync(services, $"owner-{Guid.NewGuid():N}", ct);
        Guid first = await TestTrees.AddPersonAsync(services, actor, "First", "female", ct);
        Guid second = await TestTrees.AddPersonAsync(services, actor, "Second", "female", ct);
        Guid third = await TestTrees.AddPersonAsync(services, actor, "Third", "female", ct);
        Guid stepFather = await TestTrees.AddPersonAsync(services, actor, "StepFather", "male", ct);
        Guid birthFather = await TestTrees.AddPersonAsync(services, actor, "BirthFather", "male", ct);
        Guid adoptiveMother = await TestTrees.AddPersonAsync(services, actor, "AdoptiveMother", "female", ct);
        Guid birthMother = await TestTrees.AddPersonAsync(services, actor, "BirthMother", "female", ct);
        Guid guardian = await TestTrees.AddPersonAsync(services, actor, "Guardian", "unknown", ct);
        Guid unknownFather = await TestTrees.AddPersonAsync(services, actor, "UnknownFather", "male", ct);
        Guid adoptiveFather = await TestTrees.AddPersonAsync(services, actor, "AdoptiveFather", "male", ct);
        Guid fosterFather = await TestTrees.AddPersonAsync(services, actor, "FosterFather", "male", ct);
        await LinkAsync(
            services, actor, ct,
            (stepFather, first, 0, null, "step"), (birthFather, first, 1, null, Vocabulary.Birth),
            (adoptiveMother, first, 0, null, Vocabulary.Adopted), (birthMother, first, 2, null, Vocabulary.Birth),
            (guardian, first, 0, null, "guardian"),
            (unknownFather, second, 0, null, Vocabulary.Unknown), (adoptiveFather, second, 1, null, Vocabulary.Adopted),
            (fosterFather, third, 0, null, "foster"));

        PedigreeService pedigree = services.GetRequiredService<PedigreeService>();
        PedigreeView firstView = (await pedigree.GetAsync(actor, first, PedigreeService.DefaultGenerations, ct))!;
        Assert.Equal(
            [(1, "First"), (2, "BirthFather"), (3, "BirthMother")],
            firstView.Slots.Select(s => (s.Number, s.Untrusted.NameAsWritten!)).ToArray());
        Assert.Equal(3, firstView.Slots[0].MoreParents);

        PedigreeView secondView = (await pedigree.GetAsync(actor, second, PedigreeService.DefaultGenerations, ct))!;
        Assert.Equal(
            [(1, "Second"), (2, "AdoptiveFather")],
            secondView.Slots.Select(s => (s.Number, s.Untrusted.NameAsWritten!)).ToArray());
        Assert.Equal(1, secondView.Slots[0].MoreParents);

        PedigreeView thirdView = (await pedigree.GetAsync(actor, third, PedigreeService.DefaultGenerations, ct))!;
        Assert.Equal([(1, "Third")], thirdView.Slots.Select(s => (s.Number, s.Untrusted.NameAsWritten!)).ToArray());
        Assert.Equal(1, thirdView.Slots[0].MoreParents);
    }

    [Fact]
    public async Task A_birth_parent_of_unknown_sex_takes_a_free_slot_before_an_adoptive_parent()
    {
        TestDatabase database = await postgres.CreateMigratedDatabaseAsync();
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using ServiceProvider provider = TestServices.Build(database.ConnectionString);
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        IServiceProvider services = scope.ServiceProvider;
        Actor actor = await TestActors.CreateAsync(services, $"owner-{Guid.NewGuid():N}", ct);
        Guid child = await TestTrees.AddPersonAsync(services, actor, "Child", "female", ct);
        Guid adoptiveFather = await TestTrees.AddPersonAsync(services, actor, "AdoptiveFather", "male", ct);
        Guid birthMother = await TestTrees.AddPersonAsync(services, actor, "BirthMother", "female", ct);
        Guid birthParent = await TestTrees.AddPersonAsync(services, actor, "BirthParent", "unknown", ct);
        Guid other = await TestTrees.AddPersonAsync(services, actor, "Other", "female", ct);
        Guid adoptiveMother = await TestTrees.AddPersonAsync(services, actor, "AdoptiveMother", "female", ct);
        await LinkAsync(
            services, actor, ct,
            (adoptiveFather, child, 0, null, Vocabulary.Adopted), (birthMother, child, 1, null, Vocabulary.Birth),
            (birthParent, child, 2, null, Vocabulary.Birth),
            (birthParent, other, 0, null, Vocabulary.Birth), (adoptiveMother, other, 1, null, Vocabulary.Adopted));

        PedigreeService pedigree = services.GetRequiredService<PedigreeService>();
        PedigreeView view = (await pedigree.GetAsync(actor, child, PedigreeService.DefaultGenerations, ct))!;
        Assert.Equal(
            [(1, "Child"), (2, "BirthParent"), (3, "BirthMother")],
            view.Slots.Select(s => (s.Number, s.Untrusted.NameAsWritten!)).ToArray());
        Assert.Equal(1, view.Slots[0].MoreParents);

        // With the father slot taken by the only birth parent, an adoptive mother still takes the mother slot.
        PedigreeView otherView = (await pedigree.GetAsync(actor, other, PedigreeService.DefaultGenerations, ct))!;
        Assert.Equal(
            [(1, "Other"), (2, "BirthParent"), (3, "AdoptiveMother")],
            otherView.Slots.Select(s => (s.Number, s.Untrusted.NameAsWritten!)).ToArray());
        Assert.Equal(0, otherView.Slots[0].MoreParents);
    }

    [Fact]
    public async Task The_pedigree_endpoint_serves_any_signed_in_user()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User owner) = await TestTokens.MintAsync(factory, userName: null);
        (_, User stranger) = await TestTokens.MintAsync(factory);
        Guid personId;
        using (IServiceScope scope = factory.Services.CreateScope())
        {
            Actor actor = await TestActors.ForUserAsync(scope.ServiceProvider, owner.UserName!, ct);
            personId = await TestTrees.AddPersonAsync(scope.ServiceProvider, actor, "Ana", "female", ct);
        }

        using HttpClient web = await WebTestClient.SignedInAsync(factory, owner.Id);
        HttpResponseMessage response = await web.GetAsync($"/api/persons/{personId}/pedigree", ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        JsonElement body = await response.Content.ReadFromJsonAsync<JsonElement>(ct);
        Assert.Equal(personId, body.GetProperty("rootPersonId").GetGuid());
        JsonElement slot = Assert.Single(body.GetProperty("slots").EnumerateArray());
        Assert.Equal(1, slot.GetProperty("number").GetInt32());
        Assert.Equal("Ana", slot.GetProperty("untrusted").GetProperty("nameAsWritten").GetString());

        JsonElement deeper = await WebTestClient.GetOkAsync(web, $"/api/persons/{personId}/pedigree?generations=8", ct);
        Assert.False(Assert.Single(deeper.GetProperty("slots").EnumerateArray()).GetProperty("parentsBeyond").GetBoolean());
        HttpResponseMessage tooDeep = await web.GetAsync($"/api/persons/{personId}/pedigree?generations=9", ct);
        Assert.Equal(HttpStatusCode.BadRequest, tooDeep.StatusCode);
        Assert.Equal("invalid_generations", (await tooDeep.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString());

        HttpResponseMessage missing = await web.GetAsync($"/api/persons/{Guid.NewGuid()}/pedigree", ct);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        Assert.Equal("person_not_found", (await missing.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString());

        using HttpClient other = await WebTestClient.SignedInAsync(factory, stranger.Id);
        JsonElement fromOther = await WebTestClient.GetOkAsync(other, $"/api/persons/{personId}/pedigree", ct);
        Assert.Equal(personId, fromOther.GetProperty("rootPersonId").GetGuid());

        using HttpClient anonymous = WebTestClient.Anonymous(factory);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync($"/api/persons/{personId}/pedigree", ct)).StatusCode);
    }

    [Fact]
    public async Task Each_ancestor_comes_with_life_dates_birthplace_and_how_much_is_cited()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, User owner) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        LoadedCitation baptism = await TestCitations.LoadBaptismAsync(client, ct);
        await TestCitations.LoadMarriageAsync(client, ct);
        Guid child = baptism.Persons["child"];
        Guid bare;
        using (IServiceScope scope = factory.Services.CreateScope())
        {
            Actor actor = await TestActors.ForUserAsync(scope.ServiceProvider, owner.UserName!, ct);
            bare = await TestTrees.AddPersonAsync(scope.ServiceProvider, actor, "Bare", "male", ct);
        }

        await McpTestClient.CallOkAsync(
            client,
            "create_fact",
            $$$"""{"type": "birth", "participants": [{"personId": "{{{bare}}}", "role": "child"}]}""",
            ct);

        using HttpClient web = await WebTestClient.SignedInAsync(factory, owner.Id);
        JsonElement[] slots = (await WebTestClient.GetOkAsync(web, $"/api/persons/{child}/pedigree", ct)).GetProperty("slots").EnumerateArray().ToArray();

        JsonElement groom = slots.Single(s => s.GetProperty("number").GetInt32() == 2);
        Assert.Equal("abt 1891", groom.GetProperty("life").GetProperty("birth").GetProperty("normalized").GetString());
        Assert.Equal("Maribojoc", groom.GetProperty("birthPlace").GetProperty("name").GetString());
        int groomCount = groom.GetProperty("factsAndRelationships").GetInt32();
        Assert.True(groomCount > 0);
        Assert.Equal(groomCount, groom.GetProperty("cited").GetInt32());

        JsonElement grandfather = slots.Single(s => s.GetProperty("number").GetInt32() == 4);
        Assert.False(grandfather.TryGetProperty("life", out JsonElement life) && life.ValueKind != JsonValueKind.Null);
        Assert.False(grandfather.TryGetProperty("birthPlace", out JsonElement place) && place.ValueKind != JsonValueKind.Null);
        Assert.True(grandfather.GetProperty("factsAndRelationships").GetInt32() > 0);
        Assert.Equal(grandfather.GetProperty("factsAndRelationships").GetInt32(), grandfather.GetProperty("cited").GetInt32());

        JsonElement alone = (await WebTestClient.GetOkAsync(web, $"/api/persons/{bare}/pedigree", ct)).GetProperty("slots").EnumerateArray().Single();
        Assert.Equal(1, alone.GetProperty("factsAndRelationships").GetInt32());
        Assert.Equal(0, alone.GetProperty("cited").GetInt32());
    }

    [Fact]
    public async Task Siblings_in_the_tree_are_the_other_people_the_same_parents_are_drawn_for()
    {
        TestDatabase database = await postgres.CreateMigratedDatabaseAsync();
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using ServiceProvider provider = TestServices.Build(database.ConnectionString);
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        IServiceProvider services = scope.ServiceProvider;
        Actor actor = await TestActors.CreateAsync(services, $"owner-{Guid.NewGuid():N}", ct);
        Guid father = await TestTrees.AddPersonAsync(services, actor, "Father", "male", ct);
        Guid mother = await TestTrees.AddPersonAsync(services, actor, "Mother", "female", ct);
        Guid other = await TestTrees.AddPersonAsync(services, actor, "Other Mother", "female", ct);
        Guid full = await TestTrees.AddPersonAsync(services, actor, "A Full", "female", ct);
        Guid half = await TestTrees.AddPersonAsync(services, actor, "B Half", "male", ct);
        Guid root = await TestTrees.AddPersonAsync(services, actor, "C Root", "male", ct);
        Guid fatherOnly = await TestTrees.AddPersonAsync(services, actor, "D Father Only", "male", ct);
        Guid adopted = await TestTrees.AddPersonAsync(services, actor, "E Adopted", "female", ct);
        Guid disproven = await TestTrees.AddPersonAsync(services, actor, "G Disproven", "male", ct);
        Guid step = await TestTrees.AddPersonAsync(services, actor, "H Step", "male", ct);
        await LinkAsync(
            services, actor, ct,
            (father, root, 0, null, Vocabulary.Birth), (mother, root, 0, null, Vocabulary.Birth),
            (father, full, 0, null, Vocabulary.Birth), (mother, full, 0, null, Vocabulary.Birth),
            (father, adopted, 0, null, Vocabulary.Adopted), (mother, adopted, 0, null, Vocabulary.Adopted),
            (father, half, 0, null, Vocabulary.Birth), (other, half, 0, null, Vocabulary.Birth),
            (father, fatherOnly, 0, null, Vocabulary.Birth),
            (father, disproven, 0, null, Vocabulary.Birth), (mother, disproven, 0, Vocabulary.Disproven, Vocabulary.Birth),
            (father, step, 0, null, "step"), (mother, step, 0, null, "step"));
        SiblingsService siblings = services.GetRequiredService<SiblingsService>();
        PedigreeService pedigree = services.GetRequiredService<PedigreeService>();

        // Both parents: the half-sibling, the father's children by no recorded mother and the stepchild are left out.
        TreeSiblingsView? ofRoot = await siblings.GetAsync(actor, root, ct);
        Assert.NotNull(ofRoot);
        Assert.Equal(root, ofRoot.PersonId);
        Assert.Equal([full, root, adopted], ofRoot.Children.Select(c => c.PersonId).ToArray());

        // One parent: the father's other children the tree draws no mother for, the one with a disproven mother included.
        Assert.Equal([fatherOnly, disproven], (await siblings.GetAsync(actor, fatherOnly, ct))!.Children.Select(c => c.PersonId).ToArray());

        // No parents: alone, whoever else has none.
        Assert.Equal([father], (await siblings.GetAsync(actor, father, ct))!.Children.Select(c => c.PersonId).ToArray());
        Assert.Null(await siblings.GetAsync(actor, Guid.NewGuid(), ct));

        // The pedigree counts them on every slot, the last generation read included.
        Assert.Equal(2, Assert.Single((await pedigree.GetAsync(actor, root, 1, ct))!.Slots).Siblings);
        PedigreeView? two = await pedigree.GetAsync(actor, root, 2, ct);
        Assert.Equal([2, 0, 0], two!.Slots.Select(s => s.Siblings).ToArray());
        // The father's other children: the half-sibling and the two with no mother drawn. The mother has none, and the
        // stepchild is nobody's.
        Assert.Equal([0, 3, 0], two.Slots.Select(s => s.OtherChildren).ToArray());
        Assert.Equal(1, (await pedigree.GetAsync(actor, disproven, 2, ct))!.Slots[0].Siblings);
    }

    [Fact]
    public async Task The_tree_siblings_endpoint_serves_any_signed_in_user()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User owner) = await TestTokens.MintAsync(factory, userName: null);
        Guid ana, ben;
        using (IServiceScope scope = factory.Services.CreateScope())
        {
            Actor actor = await TestActors.ForUserAsync(scope.ServiceProvider, owner.UserName!, ct);
            Guid mother = await TestTrees.AddPersonAsync(scope.ServiceProvider, actor, "Mother", "female", ct);
            ana = await TestTrees.AddPersonAsync(scope.ServiceProvider, actor, "Ana", "female", ct);
            ben = await TestTrees.AddPersonAsync(scope.ServiceProvider, actor, "Ben", "male", ct);
            await LinkAsync(scope.ServiceProvider, actor, ct, (mother, ana, 0, null, Vocabulary.Birth), (mother, ben, 0, null, Vocabulary.Birth));
        }

        using HttpClient web = await WebTestClient.SignedInAsync(factory, owner.Id);
        JsonElement body = await WebTestClient.GetOkAsync(web, $"/api/persons/{ben}/tree-siblings", ct);
        Assert.Equal(ben, body.GetProperty("personId").GetGuid());
        Assert.Equal(
            [(ana, "Ana"), (ben, "Ben")],
            body.GetProperty("children").EnumerateArray().Select(c => (c.GetProperty("personId").GetGuid(), c.GetProperty("untrusted").GetProperty("nameAsWritten").GetString()!)).ToArray());

        HttpResponseMessage missing = await web.GetAsync($"/api/persons/{Guid.NewGuid()}/tree-siblings", ct);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        Assert.Equal("person_not_found", (await missing.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString());

        using HttpClient anonymous = WebTestClient.Anonymous(factory);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync($"/api/persons/{ben}/tree-siblings", ct)).StatusCode);
    }

    private static async Task LinkAsync(
        IServiceProvider services,
        Actor actor,
        CancellationToken ct,
        params (Guid Parent, Guid Child, int Order, string? Status, string Type)[] links)
    {
        await TestWrites.RunAsync(
            services,
            actor,
            async (writes, token) =>
            {
                foreach (var l in links)
                {
                    await writes.CreateRelationshipAsync(l.Parent, l.Child, l.Type, l.Status, l.Order, null, token);
                }
            },
            ct);
    }
}
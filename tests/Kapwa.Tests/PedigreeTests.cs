using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

using Kapwa.Core;
using Kapwa.Core.Batches;
using Kapwa.Core.Conclusions;
using Kapwa.Core.Model;
using Kapwa.Core.Reads;
using Kapwa.Core.Services;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Kapwa.Tests;

public class PedigreeTests(PostgresFixture postgres)
{
    [Fact]
    public async Task The_pedigree_stops_at_the_great_grandparents_and_numbers_each_ancestor()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using ServiceProvider provider = TestServices.Build(postgres.ConnectionString);
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        (Actor actor, Guid treeId) = await TestTrees.NewTreeAsync(scope.ServiceProvider, Guid.NewGuid().ToString("N"), ct);
        Guid g1 = await TestTrees.AddPersonAsync(scope.ServiceProvider, actor, treeId, "G1", "male", ct);
        Guid g2 = await TestTrees.AddPersonAsync(scope.ServiceProvider, actor, treeId, "G2", "male", ct);
        Guid g3 = await TestTrees.AddPersonAsync(scope.ServiceProvider, actor, treeId, "G3", "male", ct);
        Guid g4 = await TestTrees.AddPersonAsync(scope.ServiceProvider, actor, treeId, "G4", "male", ct);
        Guid g5 = await TestTrees.AddPersonAsync(scope.ServiceProvider, actor, treeId, "G5", "male", ct);
        Guid m = await TestTrees.AddPersonAsync(scope.ServiceProvider, actor, treeId, "M", "female", ct);
        Guid mm = await TestTrees.AddPersonAsync(scope.ServiceProvider, actor, treeId, "MM", "female", ct);
        await LinkAsync(scope.ServiceProvider, actor, treeId, ct, (g2, g1, 0, "proven"), (m, g1, 0, "proven"), (g3, g2, 0, "proven"), (g4, g3, 0, "proven"), (g5, g4, 0, "proven"), (mm, m, 0, "proven"));

        PedigreeView? view = await scope.ServiceProvider.GetRequiredService<PedigreeService>().GetAsync(actor, treeId, g1, ct);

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
    public async Task Parents_are_chosen_by_status_order_and_sex()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using ServiceProvider provider = TestServices.Build(postgres.ConnectionString);
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        (Actor actor, Guid treeId) = await TestTrees.NewTreeAsync(scope.ServiceProvider, Guid.NewGuid().ToString("N"), ct);
        IServiceProvider services = scope.ServiceProvider;
        Guid child = await TestTrees.AddPersonAsync(services, actor, treeId, "Child", "female", ct);
        Guid d = await TestTrees.AddPersonAsync(services, actor, treeId, "D", "male", ct);
        Guid f0 = await TestTrees.AddPersonAsync(services, actor, treeId, "F0", "male", ct);
        Guid f1 = await TestTrees.AddPersonAsync(services, actor, treeId, "F1", "male", ct);
        Guid u = await TestTrees.AddPersonAsync(services, actor, treeId, "U", "unknown", ct);
        Guid w = await TestTrees.AddPersonAsync(services, actor, treeId, "W", "female", ct);
        Guid second = await TestTrees.AddPersonAsync(services, actor, treeId, "Second", "female", ct);
        Guid third = await TestTrees.AddPersonAsync(services, actor, treeId, "Third", "female", ct);

        await LinkAsync(
            services, actor, treeId, ct,
            (d, child, 0, "disproven"), (f0, child, 1, "proven"), (f1, child, 2, "proven"), (u, child, 3, "proven"), (w, child, 4, "challenged"),
            (u, second, 0, "proven"), (f0, second, 1, "proven"),
            (w, third, 0, "proven"));
        await using (KapwaDbContext db = postgres.CreateDbContext())
        {
            db.CurrentTreeId = treeId;
            Relationship fromW = await db.Relationships.SingleAsync(r => r.FromPersonId == w && r.ToPersonId == child, ct);
            fromW.Status = null;
            await db.SaveChangesAsync(ct);
        }

        PedigreeService pedigree = services.GetRequiredService<PedigreeService>();
        PedigreeView first = (await pedigree.GetAsync(actor, treeId, child, ct))!;
        Assert.Equal(
            [(1, "Child"), (2, "F0"), (3, "W")],
            first.Slots.Select(s => (s.Number, s.Untrusted.NameAsWritten!)).ToArray());
        Assert.Equal(2, first.Slots[0].MoreParents);

        PedigreeView other = (await pedigree.GetAsync(actor, treeId, second, ct))!;
        Assert.Equal(
            [(1, "Second"), (2, "F0"), (3, "U")],
            other.Slots.Select(s => (s.Number, s.Untrusted.NameAsWritten!)).ToArray());

        PedigreeView only = (await pedigree.GetAsync(actor, treeId, third, ct))!;
        Assert.Equal(
            [(1, "Third"), (3, "W")],
            only.Slots.Select(s => (s.Number, s.Untrusted.NameAsWritten!)).ToArray());
    }

    [Fact]
    public async Task A_parent_related_twice_to_a_child_is_one_parent()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using ServiceProvider provider = TestServices.Build(postgres.ConnectionString);
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        IServiceProvider services = scope.ServiceProvider;
        (Actor actor, Guid treeId) = await TestTrees.NewTreeAsync(services, Guid.NewGuid().ToString("N"), ct);
        Guid child = await TestTrees.AddPersonAsync(services, actor, treeId, "Child", "female", ct);
        Guid u = await TestTrees.AddPersonAsync(services, actor, treeId, "U", "unknown", ct);
        Guid other = await TestTrees.AddPersonAsync(services, actor, treeId, "Other", "female", ct);
        Guid f = await TestTrees.AddPersonAsync(services, actor, treeId, "F", "male", ct);
        await LinkAsync(
            services, actor, treeId, ct,
            (u, child, 0, "proven"), (u, child, 1, "proven"),
            (f, other, 0, "proven"), (f, other, 1, "challenged"));

        PedigreeService pedigree = services.GetRequiredService<PedigreeService>();
        PedigreeView first = (await pedigree.GetAsync(actor, treeId, child, ct))!;
        Assert.Equal(
            [(1, "Child"), (2, "U")],
            first.Slots.Select(s => (s.Number, s.Untrusted.NameAsWritten!)).ToArray());
        Assert.Equal(0, first.Slots[0].MoreParents);

        PedigreeView second = (await pedigree.GetAsync(actor, treeId, other, ct))!;
        Assert.Equal(
            [(1, "Other"), (2, "F")],
            second.Slots.Select(s => (s.Number, s.Untrusted.NameAsWritten!)).ToArray());
        Assert.Equal(0, second.Slots[0].MoreParents);
    }

    [Fact]
    public async Task The_pedigree_endpoint_serves_the_owner_only()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User owner, _) = await TestTokens.MintAsync(factory, TokenScope.ReadWrite, userName: null);
        (_, User stranger, _) = await TestTokens.MintAsync(factory, TokenScope.ReadWrite);
        Guid treeId;
        Guid personId;
        using (IServiceScope scope = factory.Services.CreateScope())
        {
            Actor actor = await TestActors.ReadWriteAsync(scope.ServiceProvider, owner.UserName!, ct);
            treeId = (await scope.ServiceProvider.GetRequiredService<TreeService>().CreateAsync(actor, $"tree-{Guid.NewGuid()}", null, ct)).TreeId;
            personId = await TestTrees.AddPersonAsync(scope.ServiceProvider, actor, treeId, "Ana", "female", ct);
        }

        using HttpClient web = await WebTestClient.SignedInAsync(factory, owner.Id);
        HttpResponseMessage response = await web.GetAsync($"/api/trees/{treeId}/persons/{personId}/pedigree", ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        JsonElement body = await response.Content.ReadFromJsonAsync<JsonElement>(ct);
        Assert.Equal(personId, body.GetProperty("rootPersonId").GetGuid());
        JsonElement slot = Assert.Single(body.GetProperty("slots").EnumerateArray());
        Assert.Equal(1, slot.GetProperty("number").GetInt32());
        Assert.Equal("Ana", slot.GetProperty("untrusted").GetProperty("nameAsWritten").GetString());

        HttpResponseMessage missing = await web.GetAsync($"/api/trees/{treeId}/persons/{Guid.NewGuid()}/pedigree", ct);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        Assert.Equal("person_not_found", (await missing.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString());

        using HttpClient other = await WebTestClient.SignedInAsync(factory, stranger.Id);
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync($"/api/trees/{treeId}/persons/{personId}/pedigree", ct)).StatusCode);

        using HttpClient anonymous = WebTestClient.Anonymous(factory);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync($"/api/trees/{treeId}/persons/{personId}/pedigree", ct)).StatusCode);
    }

    private static async Task LinkAsync(
        IServiceProvider services,
        Actor actor,
        Guid treeId,
        CancellationToken ct,
        params (Guid Parent, Guid Child, int Order, string Status)[] links)
    {
        BatchOperation[] operations = links
            .Select(l => (BatchOperation)new CreateRelationshipOperation(null, Vocabulary.ParentChild, new RecordRef(l.Parent, null), new RecordRef(l.Child, null), Vocabulary.Birth, l.Status, l.Order))
            .ToArray();
        await services.GetRequiredService<BatchExecutor>().ExecuteAsync(actor, new BatchRequest(treeId, operations), ct);
    }
}
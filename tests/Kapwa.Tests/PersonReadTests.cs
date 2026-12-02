using Kapwa.Core;
using Kapwa.Core.Batches;
using Kapwa.Core.Model;
using Kapwa.Core.Reads;
using Kapwa.Core.Services;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Kapwa.Tests;

public class PersonReadTests(PostgresFixture postgres)
{
    private sealed record Fixture(
        ServiceProvider Provider,
        AsyncServiceScope Scope,
        Actor Actor,
        Guid TreeId,
        string Title,
        Guid Gp,
        Guid ParentChild,
        Guid Ana,
        Guid Rosa,
        Guid F1,
        Guid R1) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            await Scope.DisposeAsync();
            await Provider.DisposeAsync();
        }
    }

    [Fact]
    public async Task A_rejected_match_is_listed_apart_and_marks_the_support_it_broke_for_review()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using Fixture data = await BuildAsync(ct);
        PersonService persons = data.Scope.ServiceProvider.GetRequiredService<PersonService>();

        PersonView before = (await persons.GetAsync(data.Actor, data.TreeId, data.Ana, ct))!;
        Assert.False(Assert.Single(Assert.Single(before.Facts, f => f.Type == "baptism").Support).NeedsReview);
        Assert.False(Assert.Single(Assert.Single(before.Relationships).Support).NeedsReview);
        PersonView rosaBefore = (await persons.GetAsync(data.Actor, data.TreeId, data.Rosa, ct))!;
        LinkedRecordPersonView linked = Assert.Single(rosaBefore.RecordPersons);
        Assert.Equal(data.Title, linked.Untrusted.SourceTitle);
        Assert.Equal("Rosa", linked.Untrusted.NameAsWritten);
        Assert.Empty(rosaBefore.RejectedRecordPersons);

        await using (KapwaDbContext db = postgres.CreateDbContext())
        {
            db.CurrentTreeId = data.TreeId;
            IdentityLink link = await db.IdentityLinks.SingleAsync(l => l.RecordPersonId == data.Gp, ct);
            link.Status = Vocabulary.Rejected;
            await db.SaveChangesAsync(ct);
        }

        PersonView rosa = (await persons.GetAsync(data.Actor, data.TreeId, data.Rosa, ct))!;
        Assert.Empty(rosa.RecordPersons);
        LinkedRecordPersonView rejected = Assert.Single(rosa.RejectedRecordPersons);
        Assert.Equal("Rosa", rejected.Untrusted.NameAsWritten);
        Assert.Equal(data.Title, rejected.Untrusted.SourceTitle);

        PersonView ana = (await persons.GetAsync(data.Actor, data.TreeId, data.Ana, ct))!;
        Assert.True(Assert.Single(Assert.Single(ana.Facts, f => f.Type == "baptism").Support).NeedsReview);
        Assert.False(Assert.Single(Assert.Single(ana.Relationships).Support).NeedsReview);
    }

    [Fact]
    public async Task A_support_link_whose_claim_is_deleted_is_left_out_instead_of_failing()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using Fixture data = await BuildAsync(ct);
        PersonService persons = data.Scope.ServiceProvider.GetRequiredService<PersonService>();

        await using (KapwaDbContext db = postgres.CreateDbContext())
        {
            db.CurrentTreeId = data.TreeId;
            Claim claim = await db.Claims.SingleAsync(c => c.Id == data.ParentChild, ct);
            claim.DeletedAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync(ct);
        }

        PersonView ana = (await persons.GetAsync(data.Actor, data.TreeId, data.Ana, ct))!;
        RelationshipView relationship = Assert.Single(ana.Relationships);
        Assert.Empty(relationship.Support);
        Assert.True(relationship.Unsourced);
        FactView baptism = Assert.Single(ana.Facts, f => f.Type == "baptism");
        Assert.Single(baptism.Support);
        Assert.False(baptism.Unsourced);
    }

    private async Task<Fixture> BuildAsync(CancellationToken ct)
    {
        ServiceProvider provider = TestServices.Build(postgres.ConnectionString);
        AsyncServiceScope scope = provider.CreateAsyncScope();
        BatchExecutor executor = scope.ServiceProvider.GetRequiredService<BatchExecutor>();
        UserService users = scope.ServiceProvider.GetRequiredService<UserService>();
        TreeService trees = scope.ServiceProvider.GetRequiredService<TreeService>();
        string id = Guid.NewGuid().ToString("N");
        await users.CreateAsync($"owner-{id}", ct);
        Actor actor = await TestActors.ReadWriteAsync(scope.ServiceProvider, $"owner-{id}", ct);
        Guid treeId = (await trees.CreateAsync(actor, $"tree-{id}", null, ct)).TreeId;
        string title = $"Libro-{id}";

        static RecordRef Ref(string name) => new(null, name);
        static RecordRef Id(Guid value) => new(value, null);

        BatchResult evidence = await executor.ExecuteAsync(
            actor,
            new BatchRequest(
                treeId,
                [
                    new CreateSourceOperation("s", title, null, null),
                    new CreateCitationOperation("cit", Ref("s"), null, null, null, "1", "F", "1", null, null, null, null),
                    new CreateRecordPersonOperation("kid", Ref("cit"), 0, "Ana"),
                    new CreateRecordPersonOperation("dad", Ref("cit"), 1, "Luis"),
                    new CreateRecordPersonOperation("gp", Ref("cit"), 2, "Rosa"),
                    new CreateClaimOperation("baptism", Ref("cit"), 0, "baptism", null, null, null, null, "primary"),
                    new CreateClaimParticipantOperation(null, Ref("baptism"), Ref("kid"), "child", null, true),
                    new CreateClaimParticipantOperation(null, Ref("baptism"), Ref("gp"), "godparent", null, false),
                    new CreateClaimOperation("pc", Ref("cit"), 1, "parent_child", null, null, null, null, "primary"),
                    new CreateClaimParticipantOperation(null, Ref("pc"), Ref("dad"), "parent", null, false),
                    new CreateClaimParticipantOperation(null, Ref("pc"), Ref("kid"), "child", null, false),
                ]),
            ct);
        Guid[] recordIds = evidence.Results.Select(r => r.RecordId).ToArray();
        Guid kid = recordIds[2];
        Guid dad = recordIds[3];
        Guid gp = recordIds[4];
        Guid baptism = recordIds[5];
        Guid parentChild = recordIds[8];

        BatchOperation[] conclusions =
        [
            new CreatePersonOperation("ana", "female", "unknown"),
            new CreatePersonOperation("luis", "male", "unknown"),
            new CreatePersonOperation("rosa", "female", "unknown"),
            new CreateFactOperation("f1", "baptism", null, null, null),
            new CreateFactParticipantOperation(null, Ref("f1"), Ref("ana"), "child", null, true),
            new CreateFactParticipantOperation(null, Ref("f1"), Ref("rosa"), "godparent", null, false),
            new CreateRelationshipOperation("r1", "parent_child", Ref("luis"), Ref("ana"), "birth", "proven"),
        ];
        BatchResult made = await executor.ExecuteAsync(actor, new BatchRequest(treeId, conclusions), ct);
        Guid Made(string name) => made.Results[conclusions.ToList().FindIndex(o => o.Ref == name)].RecordId;
        Guid ana = Made("ana");
        Guid luis = Made("luis");
        Guid rosa = Made("rosa");
        Guid f1 = Made("f1");
        Guid r1 = Made("r1");

        await executor.ExecuteAsync(
            actor,
            new BatchRequest(
                treeId,
                [
                    new CreateIdentityLinkOperation(null, Id(kid), Id(ana), "high", null),
                    new CreateIdentityLinkOperation(null, Id(dad), Id(luis), "high", null),
                    new CreateIdentityLinkOperation(null, Id(gp), Id(rosa), "high", null),
                ]),
            ct);
        await executor.ExecuteAsync(
            actor,
            new BatchRequest(
                treeId,
                [
                    new CreateSupportLinkOperation(null, Id(baptism), "fact", Id(f1), "supports", null),
                    new CreateSupportLinkOperation(null, Id(parentChild), "relationship", Id(r1), "supports", null),
                ]),
            ct);

        return new Fixture(provider, scope, actor, treeId, title, gp, parentChild, ana, rosa, f1, r1);
    }
}
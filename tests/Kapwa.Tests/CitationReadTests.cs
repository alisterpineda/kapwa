using Kapwa.Core;
using Kapwa.Core.Batches;
using Kapwa.Core.Model;
using Kapwa.Core.Reads;
using Kapwa.Core.Services;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Kapwa.Tests;

public class CitationReadTests(PostgresFixture postgres)
{
    private sealed record Fixture(
        ServiceProvider Provider,
        AsyncServiceScope Scope,
        Actor Actor,
        Guid TreeId,
        string Title,
        string Repository,
        Guid CitationId,
        Guid Gp,
        Guid Rosa,
        Guid Pedro,
        Guid R1) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            await Scope.DisposeAsync();
            await Provider.DisposeAsync();
        }
    }

    [Fact]
    public async Task A_citation_lists_its_record_persons_claims_and_what_each_claim_supports()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using Fixture data = await BuildAsync(ct);
        CitationService citations = data.Scope.ServiceProvider.GetRequiredService<CitationService>();

        CitationView view = (await citations.GetAsync(data.Actor, data.TreeId, data.CitationId, ct))!;

        Assert.Equal(data.Title, view.Source.Untrusted.Title);
        Assert.Equal(data.Repository, view.Source.Untrusted.RepositoryName);
        Assert.Equal("112", view.Untrusted.EntryNumber);
        Assert.Equal(["kid", "dad", "gp"], view.RecordPersons.Select(r => r.Untrusted.NameAsWritten == "Ana" ? "kid" : r.Untrusted.NameAsWritten == "Luis" ? "dad" : "gp").ToArray());
        Assert.Equal(
            ["Ana", "Luis", "Rosa"],
            view.RecordPersons.Select(r =>
            {
                RecordPersonLinkView link = Assert.Single(r.Links);
                Assert.Equal(Vocabulary.Asserted, link.Status);
                return link.Untrusted.NameAsWritten;
            }).ToArray());

        CitationClaimView baptism = Assert.Single(view.Claims, c => c.Type == "baptism");
        Assert.Equal([("Ana", true), ("Rosa", false)], baptism.Participants.Select(p => (p.Untrusted.NameAsWritten, p.Principal)).ToArray());
        ClaimSupportView fact = Assert.Single(baptism.Supports);
        Assert.Equal("fact", fact.TargetType);
        Assert.Equal("baptism", fact.ConclusionType);
        Assert.Equal(["Ana"], fact.Persons.Select(p => p.Untrusted.NameAsWritten).ToArray());
        Assert.False(fact.NeedsReview);
        Assert.False(fact.TargetDeleted);

        CitationClaimView parent = Assert.Single(view.Claims, c => c.Type == "parent_child");
        ClaimSupportView relationship = Assert.Single(parent.Supports);
        Assert.Equal(["Luis", "Ana"], relationship.Persons.Select(p => p.Untrusted.NameAsWritten).ToArray());
        Assert.False(relationship.NeedsReview);
    }

    [Fact]
    public async Task A_rejected_link_and_a_deleted_target_are_shown_as_such()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using Fixture data = await BuildAsync(ct);
        CitationService citations = data.Scope.ServiceProvider.GetRequiredService<CitationService>();
        BatchExecutor executor = data.Scope.ServiceProvider.GetRequiredService<BatchExecutor>();

        await using (KapwaDbContext db = postgres.CreateDbContext())
        {
            db.CurrentTreeId = data.TreeId;
            IdentityLink link = await db.IdentityLinks.SingleAsync(l => l.RecordPersonId == data.Gp, ct);
            link.Status = Vocabulary.Rejected;
            await db.SaveChangesAsync(ct);
        }

        await executor.ExecuteAsync(
            data.Actor,
            new BatchRequest(data.TreeId, [new CreateIdentityLinkOperation(null, new RecordRef(data.Gp, null), new RecordRef(data.Pedro, null), "high", null)]),
            ct);

        CitationView view = (await citations.GetAsync(data.Actor, data.TreeId, data.CitationId, ct))!;
        CitationRecordPersonView gp = view.RecordPersons.Last();
        Assert.Equal([(Vocabulary.Asserted, data.Pedro), (Vocabulary.Rejected, data.Rosa)], gp.Links.Select(l => (l.Status, l.PersonId)).ToArray());
        Assert.True(Assert.Single(Assert.Single(view.Claims, c => c.Type == "baptism").Supports).NeedsReview);

        await using (KapwaDbContext db = postgres.CreateDbContext())
        {
            db.CurrentTreeId = data.TreeId;
            Relationship relationship = await db.Relationships.SingleAsync(r => r.Id == data.R1, ct);
            relationship.DeletedAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync(ct);
        }

        view = (await citations.GetAsync(data.Actor, data.TreeId, data.CitationId, ct))!;
        ClaimSupportView deleted = Assert.Single(Assert.Single(view.Claims, c => c.Type == "parent_child").Supports);
        Assert.True(deleted.TargetDeleted);
        Assert.Empty(deleted.Persons);
        Assert.Null(deleted.ConclusionType);
        Assert.False(deleted.NeedsReview);
    }

    [Fact]
    public async Task A_citation_in_another_users_tree_is_not_found()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using Fixture data = await BuildAsync(ct);
        string id = Guid.NewGuid().ToString("N");
        await data.Scope.ServiceProvider.GetRequiredService<UserService>().CreateAsync($"other-{id}", ct);
        Actor other = await TestActors.ReadWriteAsync(data.Scope.ServiceProvider, $"other-{id}", ct);

        CitationView? view = await data.Scope.ServiceProvider.GetRequiredService<CitationService>().GetAsync(other, data.TreeId, data.CitationId, ct);

        Assert.Null(view);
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
        string repository = $"Archivo-{id}";

        static RecordRef Ref(string name) => new(null, name);
        static RecordRef Id(Guid value) => new(value, null);

        BatchOperation[] evidenceOperations =
        [
            new CreateRepositoryOperation("repo", repository),
            new CreateSourceOperation("s", title, null, null, Ref("repo")),
            new CreateCitationOperation("cit", Ref("s"), null, null, null, "112", "F", "1", null, null, null, null),
            new CreateRecordPersonOperation("gp", Ref("cit"), 2, "Rosa"),
            new CreateRecordPersonOperation("kid", Ref("cit"), 0, "Ana"),
            new CreateRecordPersonOperation("dad", Ref("cit"), 1, "Luis"),
            new CreateClaimOperation("baptism", Ref("cit"), 0, "baptism", null, null, null, null, "primary"),
            new CreateClaimParticipantOperation(null, Ref("baptism"), Ref("kid"), "child", null, true),
            new CreateClaimParticipantOperation(null, Ref("baptism"), Ref("gp"), "godparent", null, false),
            new CreateClaimOperation("pc", Ref("cit"), 1, "parent_child", null, null, null, null, "primary"),
            new CreateClaimParticipantOperation(null, Ref("pc"), Ref("dad"), "parent", null, false),
            new CreateClaimParticipantOperation(null, Ref("pc"), Ref("kid"), "child", null, false),
        ];
        BatchResult evidence = await executor.ExecuteAsync(actor, new BatchRequest(treeId, evidenceOperations), ct);
        Guid Evidence(string name) => evidence.Results[evidenceOperations.ToList().FindIndex(o => o.Ref == name)].RecordId;
        Guid citationId = Evidence("cit");
        Guid gp = Evidence("gp");
        Guid kid = Evidence("kid");
        Guid dad = Evidence("dad");
        Guid baptism = Evidence("baptism");
        Guid parentChild = Evidence("pc");

        BatchOperation[] conclusions =
        [
            new CreatePersonOperation("ana", "female", "unknown"),
            new CreatePersonOperation("luis", "male", "unknown"),
            new CreatePersonOperation("rosa", "female", "unknown"),
            new CreatePersonOperation("pedro", "male", "unknown"),
            new CreatePersonNameOperation(null, Ref("ana"), "Ana", 0),
            new CreatePersonNameOperation(null, Ref("luis"), "Luis", 0),
            new CreatePersonNameOperation(null, Ref("rosa"), "Rosa", 0),
            new CreatePersonNameOperation(null, Ref("pedro"), "Pedro", 0),
            new CreateFactOperation("f1", "baptism", null, null, null),
            new CreateFactParticipantOperation(null, Ref("f1"), Ref("ana"), "child", null, true),
            new CreateFactParticipantOperation(null, Ref("f1"), Ref("rosa"), "godparent", null, false),
            new CreateRelationshipOperation("r1", "parent_child", Ref("luis"), Ref("ana"), "birth", "proven"),
        ];
        BatchResult made = await executor.ExecuteAsync(actor, new BatchRequest(treeId, conclusions), ct);
        Guid Made(string name) => made.Results[conclusions.ToList().FindIndex(o => o.Ref == name)].RecordId;
        Guid rosa = Made("rosa");

        await executor.ExecuteAsync(
            actor,
            new BatchRequest(
                treeId,
                [
                    new CreateIdentityLinkOperation(null, Id(kid), Id(Made("ana")), "high", null),
                    new CreateIdentityLinkOperation(null, Id(dad), Id(Made("luis")), "high", null),
                    new CreateIdentityLinkOperation(null, Id(gp), Id(rosa), "high", null),
                ]),
            ct);
        await executor.ExecuteAsync(
            actor,
            new BatchRequest(
                treeId,
                [
                    new CreateSupportLinkOperation(null, Id(baptism), "fact", Id(Made("f1")), "supports", null),
                    new CreateSupportLinkOperation(null, Id(parentChild), "relationship", Id(Made("r1")), "supports", null),
                ]),
            ct);

        return new Fixture(provider, scope, actor, treeId, title, repository, citationId, gp, rosa, Made("pedro"), Made("r1"));
    }
}
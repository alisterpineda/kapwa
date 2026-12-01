using Kapwa.Core;
using Kapwa.Core.Batches;
using Kapwa.Core.Model;
using Kapwa.Core.Services;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Kapwa.Tests;

public class SupportLinkBatchTests(PostgresFixture postgres)
{
    [Fact]
    public async Task Support_link_is_written_only_when_the_claim_participants_resolve_to_the_persons_on_the_conclusion()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using ServiceProvider provider = TestServices.Build(postgres.ConnectionString);
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        BatchExecutor executor = scope.ServiceProvider.GetRequiredService<BatchExecutor>();
        UserService users = scope.ServiceProvider.GetRequiredService<UserService>();
        TreeService trees = scope.ServiceProvider.GetRequiredService<TreeService>();
        string id = Guid.NewGuid().ToString("N");
        await users.CreateAsync($"owner-{id}", ct);
        Actor actor = await TestActors.ReadWriteAsync(scope.ServiceProvider, $"owner-{id}", ct);
        Guid treeId = (await trees.CreateAsync(actor, $"tree-{id}", null, ct)).TreeId;

        static RecordRef Ref(string name) => new(null, name);
        static RecordRef Id(Guid value) => new(value, null);

        BatchResult evidence = await executor.ExecuteAsync(
            actor,
            new BatchRequest(
                treeId,
                [
                    new CreateSourceOperation("s", $"Register {id}", null, null),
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
        static Guid Made(BatchResult result, string name, IReadOnlyList<BatchOperation> operations) =>
            result.Results[operations.ToList().FindIndex(o => o.Ref == name)].RecordId;

        BatchOperation[] conclusions =
        [
            new CreatePersonOperation("ana", "female", "unknown"),
            new CreatePersonOperation("luis", "male", "unknown"),
            new CreatePersonOperation("rosa", "female", "unknown"),
            new CreatePersonOperation("pedro", "male", "unknown"),
            new CreateFactOperation("f1", "baptism", null, null, null),
            new CreateFactParticipantOperation(null, Ref("f1"), Ref("ana"), "child", null, true),
            new CreateFactParticipantOperation(null, Ref("f1"), Ref("rosa"), "godparent", null, false),
            new CreateFactOperation("f2", "baptism", null, null, null),
            new CreateFactParticipantOperation(null, Ref("f2"), Ref("ana"), "child", null, true),
            new CreateFactParticipantOperation(null, Ref("f2"), Ref("rosa"), "witness", null, false),
            new CreateFactOperation("f3", "birth", null, null, null),
            new CreateFactParticipantOperation(null, Ref("f3"), Ref("ana"), "child", null, true),
            new CreateRelationshipOperation("r1", "parent_child", Ref("luis"), Ref("ana"), "birth", "proven"),
            new CreateRelationshipOperation("r2", "parent_child", Ref("ana"), Ref("luis"), "birth", "proven"),
        ];
        BatchResult made = await executor.ExecuteAsync(actor, new BatchRequest(treeId, conclusions), ct);

        // The evidence batch holds the same refs in the same order as the operations it was built from.
        Guid[] recordIds = evidence.Results.Select(r => r.RecordId).ToArray();
        Guid kid = recordIds[2];
        Guid dad = recordIds[3];
        Guid gp = recordIds[4];
        Guid baptism = recordIds[5];
        Guid parentChild = recordIds[8];
        Guid ana = Made(made, "ana", conclusions);
        Guid luis = Made(made, "luis", conclusions);
        Guid rosa = Made(made, "rosa", conclusions);
        Guid pedro = Made(made, "pedro", conclusions);
        Guid f1 = Made(made, "f1", conclusions);
        Guid f2 = Made(made, "f2", conclusions);
        Guid f3 = Made(made, "f3", conclusions);
        Guid r1 = Made(made, "r1", conclusions);
        Guid r2 = Made(made, "r2", conclusions);

        static BatchOperation Support(Guid claim, string targetType, Guid target) =>
            new CreateSupportLinkOperation(null, Id(claim), targetType, Id(target), "supports", null);
        Task Refuse(string code, params BatchOperation[] operations) =>
            BatchAssert.RejectedAsync(executor, actor, treeId, operations, code, ct);

        await Refuse("participant_not_linked", Support(baptism, "fact", f1));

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

        BatchResult linked = await executor.ExecuteAsync(actor, new BatchRequest(treeId, [Support(baptism, "fact", f1)]), ct);
        Assert.Equal("support_link", Assert.Single(linked.Results).RecordType);
        await using (KapwaDbContext read = postgres.CreateDbContext())
        {
            read.CurrentTreeId = treeId;
            AuditEntry entry = await read.AuditEntries.SingleAsync(a => a.BatchId == linked.BatchId, ct);
            Assert.Equal("support_link", entry.RecordType);
            Assert.Equal(AuditOperationType.Link, entry.OperationType);
            SupportLink stored = await read.SupportLinks.SingleAsync(l => l.Id == linked.Results[0].RecordId, ct);
            Assert.Equal((baptism, "fact", f1, "supports"), (stored.ClaimId, stored.TargetType, stored.TargetId, stored.Stance));
        }

        await Refuse("support_exists", Support(baptism, "fact", f1));
        await Refuse("support_inconsistent", Support(baptism, "fact", f2));
        await Refuse("support_inconsistent", Support(baptism, "fact", f3));
        await executor.ExecuteAsync(actor, new BatchRequest(treeId, [Support(parentChild, "relationship", r1)]), ct);
        await Refuse("support_inconsistent", Support(parentChild, "relationship", r2));
        await Refuse("support_inconsistent", Support(baptism, "relationship", r1));
        await Refuse("record_not_found", Support(baptism, "fact", r1));
        await Refuse("invalid_value", new CreateSupportLinkOperation(null, Id(baptism), "name", Id(f1), "supports", null));
        await Refuse("invalid_value", new CreateSupportLinkOperation(null, Id(baptism), "fact", Id(f3), "mentions", null));
        await Refuse("invalid_text", new CreateSupportLinkOperation(null, Id(baptism), "fact", Id(f3), "supports", "a\0b"));

        await Refuse(
            "support_inconsistent",
            new CreateFactOperation("f4", "baptism", null, null, null),
            new CreateFactParticipantOperation(null, Ref("f4"), Id(ana), "child", null, true),
            new CreateFactParticipantOperation(null, Ref("f4"), Id(pedro), "godparent", null, false),
            new CreateSupportLinkOperation(null, Id(baptism), "fact", Ref("f4"), "supports", null));

        BatchResult extra = await executor.ExecuteAsync(
            actor,
            new BatchRequest(
                treeId,
                [
                    new CreateFactOperation("f5", "baptism", null, null, null),
                    new CreateFactParticipantOperation(null, Ref("f5"), Id(ana), "child", null, true),
                    new CreateFactParticipantOperation(null, Ref("f5"), Id(rosa), "godparent", null, false),
                    new CreateFactParticipantOperation(null, Ref("f5"), Id(pedro), "witness", null, false),
                    new CreateSupportLinkOperation(null, Id(baptism), "fact", Ref("f5"), "supports", "extra witness"),
                ]),
            ct);
        Assert.Equal("support_link", extra.Results[^1].RecordType);

        await using KapwaDbContext after = postgres.CreateDbContext();
        after.CurrentTreeId = treeId;
        Assert.Equal(3, await after.SupportLinks.CountAsync(ct));
        Assert.Equal(4, await after.Facts.CountAsync(ct));
    }
}
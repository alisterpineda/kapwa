using Kapwa.Core;
using Kapwa.Core.Batches;
using Kapwa.Core.Model;
using Kapwa.Core.Services;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Kapwa.Tests;

public class ConclusionBatchTests(PostgresFixture postgres)
{
    [Fact]
    public async Task Persons_names_facts_and_relationships_are_written_as_versioned_audited_rows()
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
        Guid otherTreeId = (await trees.CreateAsync(actor, $"other-{id}", null, ct)).TreeId;

        BatchResult result = await executor.ExecuteAsync(
            actor,
            new BatchRequest(
                treeId,
                [
                    new CreatePersonOperation("p1", "male", "deceased"),
                    new CreatePersonOperation("p2", "female", "unknown"),
                    new CreatePersonNameOperation(null, new RecordRef(null, "p2"), "Ana Cruz", 0),
                    new CreateFactOperation("f", "birth", null, null, null),
                    new CreateFactParticipantOperation(null, new RecordRef(null, "f"), new RecordRef(null, "p2"), "child", null, true),
                    new CreateRelationshipOperation(null, "parent_child", new RecordRef(null, "p1"), new RecordRef(null, "p2"), "birth", "proven"),
                ]),
            ct);

        Assert.Equal(["person", "person", "person_name", "fact", "fact_participant", "relationship"], result.Results.Select(r => r.RecordType));
        Assert.All(result.Results, r => Assert.Equal(1, r.Version));
        Guid p1 = result.Results[0].RecordId;
        Guid p2 = result.Results[1].RecordId;

        await using (KapwaDbContext read = postgres.CreateDbContext())
        {
            read.CurrentTreeId = treeId;
            Relationship relationship = await read.Relationships.SingleAsync(ct);
            Assert.Equal(p1, relationship.FromPersonId);
            Assert.Equal(p2, relationship.ToPersonId);
            Assert.Equal("birth", relationship.RelationshipType);
            Assert.Equal("proven", relationship.Status);
            Assert.Equal(p2, (await read.FactParticipants.SingleAsync(ct)).PersonId);
            Assert.Equal("Ana Cruz", (await read.PersonNames.SingleAsync(ct)).NameAsWritten);

            List<AuditEntry> audit = await read.AuditEntries.Where(a => a.BatchId == result.BatchId).ToListAsync(ct);
            Assert.Equal(6, audit.Count);
            Assert.All(audit, a => Assert.Equal(AuditOperationType.Create, a.OperationType));
        }

        Task Refuse(BatchOperation operation, string code, Guid? tree = null) =>
            BatchAssert.RejectedAsync(executor, actor, tree ?? treeId, [operation], code, ct);

        await Refuse(new CreateRelationshipOperation(null, "parent_child", new RecordRef(p1, null), new RecordRef(p1, null), "birth", "proven"), "invalid_relationship");
        await Refuse(new CreateFactOperation(null, "parent_child", null, null, null), "unknown_type");
        await Refuse(new CreatePersonOperation(null, "m", "unknown"), "invalid_value");
        await Refuse(new CreatePersonNameOperation(null, new RecordRef(p1, null), "   ", 0), "invalid_text");
        await Refuse(new CreateRelationshipOperation(null, "sibling", new RecordRef(p1, null), new RecordRef(p2, null), "birth", "proven"), "invalid_value");

        BatchResult elsewhere = await executor.ExecuteAsync(actor, new BatchRequest(otherTreeId, [new CreatePersonOperation(null, "unknown", "unknown")]), ct);
        await Refuse(
            new CreateFactParticipantOperation(null, new RecordRef(result.Results[3].RecordId, null), new RecordRef(elsewhere.Results[0].RecordId, null), "child", null, false),
            "record_not_found");

        await using KapwaDbContext after = postgres.CreateDbContext();
        after.CurrentTreeId = treeId;
        Assert.Equal(2, await after.Persons.CountAsync(ct));
        Assert.Equal(1, await after.Relationships.CountAsync(ct));
    }
}
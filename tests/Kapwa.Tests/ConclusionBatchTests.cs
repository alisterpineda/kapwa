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

    [Fact]
    public async Task A_fact_and_a_relationship_are_cited_and_updated_as_versioned_audited_rows()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using ServiceProvider provider = TestServices.Build(postgres.ConnectionString);
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        BatchExecutor executor = scope.ServiceProvider.GetRequiredService<BatchExecutor>();
        string id = Guid.NewGuid().ToString("N");
        (Actor actor, Guid treeId) = await TestTrees.NewTreeAsync(scope.ServiceProvider, id, ct);

        BatchResult first = await executor.ExecuteAsync(
            actor,
            new BatchRequest(
                treeId,
                [
                    new CreateSourceOperation("s", $"Register {id}", null, null),
                    new CreateCitationOperation("c", new RecordRef(null, "s"), null, null, null, "1", "F", "1", null, null, null, null),
                    new CreatePersonOperation("p1", "male", "unknown"),
                    new CreatePersonOperation("p2", "female", "unknown"),
                    new CreateFactOperation("f", "birth", null, null, null),
                    new CreateFactParticipantOperation(null, new RecordRef(null, "f"), new RecordRef(null, "p2"), "child", null, true),
                    new CreateRelationshipOperation("r", "parent_child", new RecordRef(null, "p1"), new RecordRef(null, "p2"), "birth", "proven"),
                    new CreateCitationLinkOperation("lf", new RecordRef(null, "c"), 0, new RecordRef(null, "f"), null, "born at the house", null, true),
                    new CreateCitationLinkOperation("lr", new RecordRef(null, "c"), 1, null, new RecordRef(null, "r"), "son of", "stated", false),
                ]),
            ct);

        Guid citationId = first.Results[1].RecordId;
        Guid factId = first.Results[4].RecordId;
        Guid relationshipId = first.Results[6].RecordId;
        Guid factLinkId = first.Results[7].RecordId;
        Guid relationshipLinkId = first.Results[8].RecordId;
        Assert.Equal(["citation_link", "citation_link"], first.Results.Skip(7).Select(r => r.RecordType));

        await using (KapwaDbContext read = postgres.CreateDbContext())
        {
            read.CurrentTreeId = treeId;
            CitationLink factLink = await read.CitationLinks.SingleAsync(l => l.Id == factLinkId, ct);
            Assert.Equal((citationId, 0, factId, (Guid?)null, "born at the house", null, true), (factLink.CitationId, factLink.Position, factLink.FactId, factLink.RelationshipId, factLink.Quote, factLink.Note, factLink.CreatedTarget));
            CitationLink relationshipLink = await read.CitationLinks.SingleAsync(l => l.Id == relationshipLinkId, ct);
            Assert.Equal((relationshipId, (Guid?)null, "son of", "stated", false), (relationshipLink.RelationshipId, relationshipLink.FactId, relationshipLink.Quote, relationshipLink.Note, relationshipLink.CreatedTarget));

            List<AuditEntry> linked = await read.AuditEntries.Where(a => a.BatchId == first.BatchId && a.RecordType == "citation_link").ToListAsync(ct);
            Assert.Equal(2, linked.Count);
            Assert.All(linked, a => Assert.Equal(AuditOperationType.Link, a.OperationType));
        }

        BatchResult second = await executor.ExecuteAsync(
            actor,
            new BatchRequest(
                treeId,
                [
                    new UpdateFactOperation(null, new RecordRef(factId, null), null, null, "Loon"),
                    new UpdateRelationshipOperation(null, new RecordRef(relationshipId, null), "birth", "challenged"),
                    new UpdateCitationLinkOperation(null, new RecordRef(factLinkId, null), "born in the house", null),
                ]),
            ct);
        Assert.Equal(["fact", "relationship", "citation_link"], second.Results.Select(r => r.RecordType));
        Assert.All(second.Results, r => Assert.Equal(2, r.Version));

        await using (KapwaDbContext read = postgres.CreateDbContext())
        {
            read.CurrentTreeId = treeId;
            Assert.Equal("Loon", (await read.Facts.SingleAsync(ct)).PlaceAsWritten);
            Assert.Equal("challenged", (await read.Relationships.SingleAsync(ct)).Status);
            Assert.Equal("born in the house", (await read.CitationLinks.SingleAsync(l => l.Id == factLinkId, ct)).Quote);

            List<AuditEntry> audit = await read.AuditEntries.Where(a => a.BatchId == second.BatchId).OrderBy(a => a.Sequence).ToListAsync(ct);
            Assert.All(audit, a => Assert.Equal(AuditOperationType.Update, a.OperationType));
            Assert.Contains("\"placeAsWritten\": null", audit[0].Before);
            Assert.Contains("Loon", audit[0].After);
            Assert.Contains("proven", audit[1].Before);
            Assert.Contains("challenged", audit[1].After);
            Assert.Contains("born at the house", audit[2].Before);
            Assert.Contains("born in the house", audit[2].After);
        }

        Task Refuse(BatchOperation operation, string code) => BatchAssert.RejectedAsync(executor, actor, treeId, [operation], code, ct);

        await Refuse(new CreateCitationLinkOperation(null, new RecordRef(citationId, null), 2, new RecordRef(factId, null), new RecordRef(relationshipId, null), null, null, false), "invalid_value");
        await Refuse(new CreateCitationLinkOperation(null, new RecordRef(citationId, null), 2, null, null, null, null, false), "invalid_value");
        await Refuse(new UpdateRelationshipOperation(null, new RecordRef(relationshipId, null), "sibling", "proven"), "invalid_value");
        await Refuse(new UpdateRelationshipOperation(null, new RecordRef(relationshipId, null), "birth", null), "invalid_value");

        BatchResult marital = await executor.ExecuteAsync(actor, new BatchRequest(treeId, [new CreateFactOperation(null, "marital_status", "single", null, null)]), ct);
        Guid maritalId = marital.Results[0].RecordId;
        await Refuse(new UpdateFactOperation(null, new RecordRef(maritalId, null), "soltero", null, null), "invalid_value");
        await executor.ExecuteAsync(actor, new BatchRequest(treeId, [new UpdateFactOperation(null, new RecordRef(maritalId, null), "widowed", null, null)]), ct);
        await using KapwaDbContext after = postgres.CreateDbContext();
        after.CurrentTreeId = treeId;
        Assert.Equal("widowed", (await after.Facts.SingleAsync(f => f.Id == maritalId, ct)).Value);
    }
}
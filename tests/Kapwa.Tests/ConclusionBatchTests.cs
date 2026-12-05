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
        TestDatabase database = await postgres.CreateMigratedDatabaseAsync();
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using ServiceProvider provider = TestServices.Build(database.ConnectionString);
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        BatchExecutor executor = scope.ServiceProvider.GetRequiredService<BatchExecutor>();
        UserService users = scope.ServiceProvider.GetRequiredService<UserService>();
        string id = Guid.NewGuid().ToString("N");
        await users.CreateAsync($"owner-{id}", ct);
        Actor actor = await TestActors.ReadWriteAsync(scope.ServiceProvider, $"owner-{id}", ct);

        BatchResult result = await executor.ExecuteAsync(
            actor,
            new BatchRequest(
                [
                    new CreatePersonOperation("p1", "male", "deceased"),
                    new CreatePersonOperation("p2", "female", "unknown"),
                    new CreatePersonNameOperation(null, new RecordRef(null, "p2"), "Ana Cruz", 0),
                    new CreateFactOperation("f", "birth", null, null, null),
                    new CreateFactParticipantOperation(null, new RecordRef(null, "f"), new RecordRef(null, "p2"), "child", null),
                    new CreateRelationshipOperation(null, "parent_child", new RecordRef(null, "p1"), new RecordRef(null, "p2"), "birth", "proven"),
                ]),
            ct);

        Assert.Equal(["person", "person", "person_name", "fact", "fact_participant", "relationship"], result.Results.Select(r => r.RecordType));
        Assert.All(result.Results, r => Assert.Equal(1, r.Version));
        Guid p1 = result.Results[0].RecordId;
        Guid p2 = result.Results[1].RecordId;

        await using (KapwaDbContext read = database.CreateDbContext())
        {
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

        Task Refuse(BatchOperation operation, string code) =>
            BatchAssert.RejectedAsync(executor, actor, [operation], code, ct);

        await Refuse(new CreateRelationshipOperation(null, "parent_child", new RecordRef(p1, null), new RecordRef(p1, null), "birth", "proven"), "invalid_relationship");
        await Refuse(new CreateFactOperation(null, "parent_child", null, null, null), "unknown_type");
        await Refuse(new CreatePersonOperation(null, "m", "unknown"), "invalid_value");
        await Refuse(new CreatePersonNameOperation(null, new RecordRef(p1, null), "   ", 0), "invalid_text");
        await Refuse(new CreateRelationshipOperation(null, "sibling", new RecordRef(p1, null), new RecordRef(p2, null), "birth", "proven"), "invalid_value");

        await using KapwaDbContext after = database.CreateDbContext();
        Assert.Equal(2, await after.Persons.CountAsync(ct));
        Assert.Equal(1, await after.Relationships.CountAsync(ct));
    }

    [Fact]
    public async Task A_fact_and_a_relationship_are_cited_and_updated_as_versioned_audited_rows()
    {
        TestDatabase database = await postgres.CreateMigratedDatabaseAsync();
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using ServiceProvider provider = TestServices.Build(database.ConnectionString);
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        BatchExecutor executor = scope.ServiceProvider.GetRequiredService<BatchExecutor>();
        string id = Guid.NewGuid().ToString("N");
        Actor actor = await TestActors.CreateReadWriteAsync(scope.ServiceProvider, $"owner-{id}", ct);

        BatchResult first = await executor.ExecuteAsync(
            actor,
            new BatchRequest(
                [
                    new CreateSourceOperation("s", $"Register {id}"),
                    new CreateCitationOperation("c", new RecordRef(null, "s"), null, null, null, "1", "F", "1", null, null),
                    new CreatePersonOperation("p1", "male", "unknown"),
                    new CreatePersonOperation("p2", "female", "unknown"),
                    new CreateFactOperation("f", "birth", null, null, null),
                    new CreateFactParticipantOperation(null, new RecordRef(null, "f"), new RecordRef(null, "p2"), "child", null),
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

        await using (KapwaDbContext read = database.CreateDbContext())
        {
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
                [
                    new UpdateFactOperation(null, new RecordRef(factId, null), null, null, "Loon"),
                    new UpdateRelationshipOperation(null, new RecordRef(relationshipId, null), "birth", "challenged"),
                    new UpdateCitationLinkOperation(null, new RecordRef(factLinkId, null), "born in the house", null),
                ]),
            ct);
        Assert.Equal(["fact", "relationship", "citation_link"], second.Results.Select(r => r.RecordType));
        Assert.All(second.Results, r => Assert.Equal(2, r.Version));

        await using (KapwaDbContext read = database.CreateDbContext())
        {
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

        Task Refuse(BatchOperation operation, string code) => BatchAssert.RejectedAsync(executor, actor, [operation], code, ct);

        await Refuse(new CreateCitationLinkOperation(null, new RecordRef(citationId, null), 2, new RecordRef(factId, null), new RecordRef(relationshipId, null), null, null, false), "invalid_value");
        await Refuse(new CreateCitationLinkOperation(null, new RecordRef(citationId, null), 2, null, null, null, null, false), "invalid_value");
        await Refuse(new UpdateRelationshipOperation(null, new RecordRef(relationshipId, null), "sibling", "proven"), "invalid_value");
        await Refuse(new UpdateRelationshipOperation(null, new RecordRef(relationshipId, null), "birth", null), "invalid_value");

        BatchResult marital = await executor.ExecuteAsync(actor, new BatchRequest([new CreateFactOperation(null, "marital_status", "single", null, null)]), ct);
        Guid maritalId = marital.Results[0].RecordId;
        await Refuse(new UpdateFactOperation(null, new RecordRef(maritalId, null), "soltero", null, null), "invalid_value");
        await executor.ExecuteAsync(actor, new BatchRequest([new UpdateFactOperation(null, new RecordRef(maritalId, null), "widowed", null, null)]), ct);
        await using KapwaDbContext after = database.CreateDbContext();
        Assert.Equal("widowed", (await after.Facts.SingleAsync(f => f.Id == maritalId, ct)).Value);
    }

    [Fact]
    public async Task Notes_on_a_fact_and_a_relationship_are_stored_audited_limited_and_cleared_by_an_update_without_them()
    {
        TestDatabase database = await postgres.CreateMigratedDatabaseAsync();
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using ServiceProvider provider = TestServices.Build(database.ConnectionString);
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        BatchExecutor executor = scope.ServiceProvider.GetRequiredService<BatchExecutor>();
        string id = Guid.NewGuid().ToString("N");
        Actor actor = await TestActors.CreateReadWriteAsync(scope.ServiceProvider, $"owner-{id}", ct);

        BatchResult created = await executor.ExecuteAsync(
            actor,
            new BatchRequest(
                [
                    new CreatePersonOperation("p1", "male", "deceased"),
                    new CreatePersonOperation("p2", "female", "unknown"),
                    new CreateFactOperation("f", "birth", null, null, null, Notes: "fact reasoning"),
                    new CreateRelationshipOperation("r", "parent_child", new RecordRef(null, "p1"), new RecordRef(null, "p2"), "birth", "proven", Notes: "relationship reasoning"),
                ]),
            ct);
        Guid factId = created.Results[2].RecordId;
        Guid relationshipId = created.Results[3].RecordId;

        async Task<(string? Fact, string? Relationship)> StoredAsync()
        {
            await using KapwaDbContext read = database.CreateDbContext();
            return (
                (await read.Facts.SingleAsync(f => f.Id == factId, ct)).Notes,
                (await read.Relationships.SingleAsync(r => r.Id == relationshipId, ct)).Notes);
        }

        Assert.Equal(("fact reasoning", "relationship reasoning"), await StoredAsync());
        await using (KapwaDbContext read = database.CreateDbContext())
        {
            List<AuditEntry> audit = await read.AuditEntries.Where(a => a.BatchId == created.BatchId).ToListAsync(ct);
            Assert.Contains("\"notes\": \"fact reasoning\"", audit.Single(a => a.RecordId == factId).After);
            Assert.Contains("\"notes\": \"relationship reasoning\"", audit.Single(a => a.RecordId == relationshipId).After);
        }

        BatchResult changed = await executor.ExecuteAsync(
            actor,
            new BatchRequest(
                [
                    new UpdateFactOperation(null, new RecordRef(factId, null), null, null, null, Notes: "new fact reasoning"),
                    new UpdateRelationshipOperation(null, new RecordRef(relationshipId, null), "birth", "proven", "new relationship reasoning"),
                ]),
            ct);
        Assert.Equal(("new fact reasoning", "new relationship reasoning"), await StoredAsync());
        await using (KapwaDbContext read = database.CreateDbContext())
        {
            List<AuditEntry> audit = await read.AuditEntries.Where(a => a.BatchId == changed.BatchId).ToListAsync(ct);
            AuditEntry fact = audit.Single(a => a.RecordId == factId);
            Assert.Contains("fact reasoning", fact.Before);
            Assert.DoesNotContain("new fact reasoning", fact.Before);
            Assert.Contains("new fact reasoning", fact.After);
            AuditEntry relationship = audit.Single(a => a.RecordId == relationshipId);
            Assert.Contains("\"notes\": \"relationship reasoning\"", relationship.Before);
            Assert.Contains("new relationship reasoning", relationship.After);
        }

        await executor.ExecuteAsync(
            actor,
            new BatchRequest(
                [
                    new UpdateFactOperation(null, new RecordRef(factId, null), null, null, null),
                    new UpdateRelationshipOperation(null, new RecordRef(relationshipId, null), "birth", "proven"),
                ]),
            ct);
        Assert.Equal((null, null), await StoredAsync());

        string tooLong = new('x', 65537);
        await BatchAssert.RejectedAsync(executor, actor, [new CreateFactOperation(null, "birth", null, null, null, Notes: tooLong)], "invalid_text", ct);
        await BatchAssert.RejectedAsync(executor, actor, [new UpdateFactOperation(null, new RecordRef(factId, null), null, null, null, Notes: tooLong)], "invalid_text", ct);
        await BatchAssert.RejectedAsync(
            executor, actor,
            [new CreateRelationshipOperation(null, "parent_child", new RecordRef(null, "p1"), new RecordRef(null, "p2"), "birth", "proven", Notes: tooLong)],
            "invalid_text", ct);
        await BatchAssert.RejectedAsync(executor, actor, [new UpdateRelationshipOperation(null, new RecordRef(relationshipId, null), "birth", "proven", tooLong)], "invalid_text", ct);
    }

    [Fact]
    public async Task A_second_user_writes_to_records_the_first_user_created()
    {
        TestDatabase database = await postgres.CreateMigratedDatabaseAsync();
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using ServiceProvider provider = TestServices.Build(database.ConnectionString);
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        BatchExecutor executor = scope.ServiceProvider.GetRequiredService<BatchExecutor>();
        string id = Guid.NewGuid().ToString("N");
        Actor first = await TestActors.CreateReadWriteAsync(scope.ServiceProvider, $"first-{id}", ct);
        Actor second = await TestActors.CreateReadWriteAsync(scope.ServiceProvider, $"second-{id}", ct);
        Assert.NotEqual(first.UserId, second.UserId);

        Guid theirs = await TestTrees.AddPersonAsync(scope.ServiceProvider, first, "Ana", "female", ct);

        BatchResult result = await executor.ExecuteAsync(
            second,
            new BatchRequest(
                [
                    new CreatePersonOperation("child", "male", "unknown"),
                    new CreateRelationshipOperation(null, "parent_child", new RecordRef(theirs, null), new RecordRef(null, "child"), "birth", "proven"),
                ]),
            ct);

        await using KapwaDbContext read = database.CreateDbContext();
        Relationship relationship = await read.Relationships.SingleAsync(ct);
        Assert.Equal(theirs, relationship.FromPersonId);
        Assert.Equal(result.Results[0].RecordId, relationship.ToPersonId);
        List<AuditEntry> audit = await read.AuditEntries.Where(a => a.BatchId == result.BatchId).ToListAsync(ct);
        Assert.Equal(2, audit.Count);
        Assert.All(audit, a => Assert.Equal(second.UserId, a.ActorUserId));
    }
}
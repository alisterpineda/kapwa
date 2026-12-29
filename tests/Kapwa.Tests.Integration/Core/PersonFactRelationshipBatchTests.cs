using Kapwa.Core;
using Kapwa.Core.Model;
using Kapwa.Core.Services;
using Kapwa.Core.Writes;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Kapwa.Tests.Integration.Core;

public class PersonFactRelationshipBatchTests(PostgresFixture postgres)
{
    [Fact]
    public async Task Persons_names_facts_and_relationships_are_written_as_versioned_audited_rows()
    {
        TestDatabase database = await postgres.CreateMigratedDatabaseAsync();
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using ServiceProvider provider = TestServices.Build(database.ConnectionString);
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        UserService users = scope.ServiceProvider.GetRequiredService<UserService>();
        string id = Guid.NewGuid().ToString("N");
        await users.CreateAsync($"owner-{id}", ct);
        Actor actor = await TestActors.ForUserAsync(scope.ServiceProvider, $"owner-{id}", ct);

        Guid p1 = Guid.Empty;
        Guid p2 = Guid.Empty;
        Guid batchId = await TestWrites.RunAsync(
            scope.ServiceProvider,
            actor,
            async (writes, ct) =>
            {
                p1 = await writes.CreatePersonAsync("male", null, ct);
                p2 = await writes.CreatePersonAsync("female", null, ct);
                await writes.CreatePersonNameAsync(p2, "Ana Cruz", 0, null, null, ct);
                Guid fact = await writes.CreateFactAsync("birth", null, null, null, null, 0, null, ct);
                await writes.CreateFactParticipantAsync(fact, p2, "child", null, ct);
                await writes.CreateRelationshipAsync(p1, p2, "birth", null, 0, null, ct);
            },
            ct);

        await using (KapwaDbContext read = database.CreateDbContext())
        {
            Relationship relationship = await read.Relationships.SingleAsync(ct);
            Assert.Equal(p1, relationship.FromPersonId);
            Assert.Equal(p2, relationship.ToPersonId);
            Assert.Equal("birth", relationship.RelationshipType);
            Assert.Null(relationship.Status);
            Assert.Equal(p2, (await read.FactParticipants.SingleAsync(ct)).PersonId);
            Assert.Equal("Ana Cruz", (await read.PersonNames.SingleAsync(ct)).NameAsWritten);

            List<AuditEntry> audit = await read.AuditEntries.Where(a => a.BatchId == batchId).ToListAsync(ct);
            Assert.Equal(6, audit.Count);
            Assert.All(audit, a => Assert.Equal(AuditOperationType.Create, a.OperationType));
            Assert.Equal(["person", "person", "person_name", "fact", "fact_participant", "relationship"], audit.OrderBy(a => a.Sequence).Select(a => a.RecordType));
            Assert.All(audit, a => Assert.Equal(1, a.VersionAfter));
        }

        Task Refuse(Func<TreeWrites, CancellationToken, Task> work, string code) =>
            WriteAssert.RejectedAsync(scope.ServiceProvider, actor, work, code, ct);

        await Refuse((writes, ct) => writes.CreateRelationshipAsync(p1, p1, "birth", null, 0, null, ct), "invalid_relationship");
        await Refuse((writes, ct) => writes.CreateFactAsync("parent_child", null, null, null, null, 0, null, ct), "unknown_type");
        await Refuse((writes, ct) => writes.CreatePersonAsync("m", null, ct), "invalid_value");
        await Refuse((writes, ct) => writes.CreatePersonNameAsync(p1, "   ", 0, null, null, ct), "invalid_text");
        await Refuse((writes, ct) => writes.CreateRelationshipAsync(p1, p2, "sibling", null, 0, null, ct), "invalid_value");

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
        string id = Guid.NewGuid().ToString("N");
        Actor actor = await TestActors.CreateAsync(scope.ServiceProvider, $"owner-{id}", ct);

        Guid citationId = Guid.Empty;
        Guid factId = Guid.Empty;
        Guid relationshipId = Guid.Empty;
        Guid factLinkId = Guid.Empty;
        Guid relationshipLinkId = Guid.Empty;
        Guid firstBatchId = await TestWrites.RunAsync(
            scope.ServiceProvider,
            actor,
            async (writes, ct) =>
            {
                Guid sourceId = await writes.CreateSourceAsync(new($"Register {id}"), ct);
                citationId = await writes.CreateCitationAsync(sourceId, new CitationValues("no. 1", null, null, null), ct);
                Guid p1 = await writes.CreatePersonAsync("male", null, ct);
                Guid p2 = await writes.CreatePersonAsync("female", null, ct);
                factId = await writes.CreateFactAsync("birth", null, null, null, null, 0, null, ct);
                await writes.CreateFactParticipantAsync(factId, p2, "child", null, ct);
                relationshipId = await writes.CreateRelationshipAsync(p1, p2, "birth", null, 0, null, ct);
                factLinkId = await writes.CreateCitationLinkAsync(citationId, 0, factId, null, true, ct);
                relationshipLinkId = await writes.CreateCitationLinkAsync(citationId, 1, null, relationshipId, false, ct);
            },
            ct);

        await using (KapwaDbContext read = database.CreateDbContext())
        {
            CitationLink factLink = await read.CitationLinks.SingleAsync(l => l.Id == factLinkId, ct);
            Assert.Equal((citationId, 0, factId, (Guid?)null, true), (factLink.CitationId, factLink.Position, factLink.FactId, factLink.RelationshipId, factLink.CreatedTarget));
            CitationLink relationshipLink = await read.CitationLinks.SingleAsync(l => l.Id == relationshipLinkId, ct);
            Assert.Equal((relationshipId, (Guid?)null, false), (relationshipLink.RelationshipId, relationshipLink.FactId, relationshipLink.CreatedTarget));

            List<AuditEntry> linked = await read.AuditEntries.Where(a => a.BatchId == firstBatchId && a.RecordType == "citation_link").ToListAsync(ct);
            Assert.Equal(2, linked.Count);
            Assert.All(linked, a => Assert.Equal(AuditOperationType.Link, a.OperationType));
        }

        Guid secondBatchId = await TestWrites.RunAsync(
            scope.ServiceProvider,
            actor,
            async (writes, ct) =>
            {
                await writes.UpdateFactAsync(factId, null, null, "1890", null, null, ct);
                await writes.UpdateRelationshipAsync(relationshipId, "birth", "challenged", null, ct);
            },
            ct);

        await using (KapwaDbContext read = database.CreateDbContext())
        {
            Fact updatedFact = await read.Facts.SingleAsync(ct);
            Assert.Equal(("1890", 2), (updatedFact.Date, updatedFact.Version));
            Relationship updatedRelationship = await read.Relationships.SingleAsync(ct);
            Assert.Equal(("challenged", 2), (updatedRelationship.Status, updatedRelationship.Version));

            List<AuditEntry> audit = await read.AuditEntries.Where(a => a.BatchId == secondBatchId).OrderBy(a => a.Sequence).ToListAsync(ct);
            Assert.Equal(["fact", "relationship"], audit.Select(a => a.RecordType));
            Assert.All(audit, a => Assert.Equal(AuditOperationType.Update, a.OperationType));
            Assert.Contains("\"date\": null", audit[0].Before);
            Assert.Contains("1890", audit[0].After);
            Assert.Contains("\"status\": null", audit[1].Before);
            Assert.Contains("challenged", audit[1].After);
        }

        Task Refuse(Func<TreeWrites, CancellationToken, Task> work, string code) =>
            WriteAssert.RejectedAsync(scope.ServiceProvider, actor, work, code, ct);

        await Refuse((writes, ct) => writes.CreateCitationLinkAsync(citationId, 2, factId, relationshipId, false, ct), "invalid_value");
        await Refuse((writes, ct) => writes.CreateCitationLinkAsync(citationId, 2, null, null, false, ct), "invalid_value");
        await Refuse((writes, ct) => writes.CreateCitationLinkAsync(citationId, 2, factId, null, false, ct), "already_cited");
        await Refuse((writes, ct) => writes.CreateCitationLinkAsync(citationId, 2, null, relationshipId, false, ct), "already_cited");
        await Refuse((writes, ct) => writes.UpdateRelationshipAsync(relationshipId, "sibling", null, null, ct), "invalid_value");
        await Refuse((writes, ct) => writes.UpdateRelationshipAsync(relationshipId, "birth", "proven", null, ct), "invalid_value");

        await Refuse((writes, ct) => writes.CreateFactAsync("marital_status", "single", null, null, null, 0, null, ct), "unknown_type");
    }

    [Fact]
    public async Task Notes_on_a_fact_and_a_relationship_are_stored_audited_limited_and_cleared_by_an_update_without_them()
    {
        TestDatabase database = await postgres.CreateMigratedDatabaseAsync();
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using ServiceProvider provider = TestServices.Build(database.ConnectionString);
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        string id = Guid.NewGuid().ToString("N");
        Actor actor = await TestActors.CreateAsync(scope.ServiceProvider, $"owner-{id}", ct);

        Guid factId = Guid.Empty;
        Guid relationshipId = Guid.Empty;
        Guid firstPersonId = Guid.Empty;
        Guid secondPersonId = Guid.Empty;
        Guid createdBatchId = await TestWrites.RunAsync(
            scope.ServiceProvider,
            actor,
            async (writes, ct) =>
            {
                firstPersonId = await writes.CreatePersonAsync("male", null, ct);
                secondPersonId = await writes.CreatePersonAsync("female", null, ct);
                factId = await writes.CreateFactAsync("birth", null, null, null, null, 0, "fact reasoning", ct);
                relationshipId = await writes.CreateRelationshipAsync(firstPersonId, secondPersonId, "birth", null, 0, "relationship reasoning", ct);
            },
            ct);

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
            List<AuditEntry> audit = await read.AuditEntries.Where(a => a.BatchId == createdBatchId).ToListAsync(ct);
            Assert.Contains("\"notes\": \"fact reasoning\"", audit.Single(a => a.RecordId == factId).After);
            Assert.Contains("\"notes\": \"relationship reasoning\"", audit.Single(a => a.RecordId == relationshipId).After);
        }

        Guid changedBatchId = await TestWrites.RunAsync(
            scope.ServiceProvider,
            actor,
            async (writes, ct) =>
            {
                await writes.UpdateFactAsync(factId, null, null, null, null, "new fact reasoning", ct);
                await writes.UpdateRelationshipAsync(relationshipId, "birth", null, "new relationship reasoning", ct);
            },
            ct);
        Assert.Equal(("new fact reasoning", "new relationship reasoning"), await StoredAsync());
        await using (KapwaDbContext read = database.CreateDbContext())
        {
            List<AuditEntry> audit = await read.AuditEntries.Where(a => a.BatchId == changedBatchId).ToListAsync(ct);
            AuditEntry fact = audit.Single(a => a.RecordId == factId);
            Assert.Contains("fact reasoning", fact.Before);
            Assert.DoesNotContain("new fact reasoning", fact.Before);
            Assert.Contains("new fact reasoning", fact.After);
            AuditEntry relationship = audit.Single(a => a.RecordId == relationshipId);
            Assert.Contains("\"notes\": \"relationship reasoning\"", relationship.Before);
            Assert.Contains("new relationship reasoning", relationship.After);
        }

        await TestWrites.RunAsync(
            scope.ServiceProvider,
            actor,
            async (writes, ct) =>
            {
                await writes.UpdateFactAsync(factId, null, null, null, null, null, ct);
                await writes.UpdateRelationshipAsync(relationshipId, "birth", null, null, ct);
            },
            ct);
        Assert.Equal((null, null), await StoredAsync());

        string tooLong = new('x', 65537);
        Task Refuse(Func<TreeWrites, CancellationToken, Task> work) =>
            WriteAssert.RejectedAsync(scope.ServiceProvider, actor, work, "invalid_text", ct);

        await Refuse((writes, ct) => writes.CreateFactAsync("birth", null, null, null, null, 0, tooLong, ct));
        await Refuse((writes, ct) => writes.UpdateFactAsync(factId, null, null, null, null, tooLong, ct));
        await Refuse((writes, ct) => writes.CreateRelationshipAsync(firstPersonId, secondPersonId, "birth", null, 0, tooLong, ct));
        await Refuse((writes, ct) => writes.UpdateRelationshipAsync(relationshipId, "birth", null, tooLong, ct));
    }

    [Fact]
    public async Task A_military_service_keeps_its_force_unit_and_rank_and_no_other_type_takes_them()
    {
        TestDatabase database = await postgres.CreateMigratedDatabaseAsync();
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using ServiceProvider provider = TestServices.Build(database.ConnectionString);
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        string id = Guid.NewGuid().ToString("N");
        Actor actor = await TestActors.CreateAsync(scope.ServiceProvider, $"owner-{id}", ct);

        Guid serviceId = Guid.Empty;
        Guid emptyId = Guid.Empty;
        Guid occupationId = Guid.Empty;
        await TestWrites.RunAsync(
            scope.ServiceProvider,
            actor,
            async (writes, ct) =>
            {
                serviceId = await writes.CreateFactAsync(
                    "military_service", null, new FactTypeFields(Unit: "Squadron 203", Rank: "Private"), null, null, 0, null, ct);
                emptyId = await writes.CreateFactAsync("military_service", null, FactTypeFields.Of("", null, null), null, null, 1, null, ct);
                occupationId = await writes.CreateFactAsync("occupation", null, null, null, null, 0, null, ct);
            },
            ct);

        await using (KapwaDbContext read = database.CreateDbContext())
        {
            Fact service = await read.Facts.SingleAsync(f => f.Id == serviceId, ct);
            Assert.Equal(new FactTypeFields(null, "Squadron 203", "Private"), service.Fields);
            Assert.Null((await read.Facts.SingleAsync(f => f.Id == emptyId, ct)).Fields);
        }

        Guid batchId = await TestWrites.RunAsync(
            scope.ServiceProvider,
            actor,
            (writes, ct) => writes.UpdateFactAsync(
                serviceId, null, new FactTypeFields(Unit: "Squadron 203", Rank: "Corporal"), null, null, null, ct),
            ct);

        await using (KapwaDbContext read = database.CreateDbContext())
        {
            Fact service = await read.Facts.SingleAsync(f => f.Id == serviceId, ct);
            Assert.Equal(new FactTypeFields(null, "Squadron 203", "Corporal"), service.Fields);
            Assert.Equal(2, service.Version);

            AuditEntry audit = await read.AuditEntries.SingleAsync(a => a.BatchId == batchId, ct);
            Assert.Contains("Private", audit.Before);
            Assert.Contains("Corporal", audit.After);
            Assert.DoesNotContain("Private", audit.After);
        }

        Task Refuse(Func<TreeWrites, CancellationToken, Task> work, string code) =>
            WriteAssert.RejectedAsync(scope.ServiceProvider, actor, work, code, ct);

        await Refuse((writes, ct) => writes.CreateFactAsync("birth", null, new FactTypeFields(Rank: "Private"), null, null, 0, null, ct), "invalid_value");
        await Refuse((writes, ct) => writes.UpdateFactAsync(occupationId, null, new FactTypeFields(Unit: "Squadron 203"), null, null, null, ct), "invalid_value");
        await Refuse((writes, ct) => writes.CreateFactAsync("military_service", "Private", null, null, null, 0, null, ct), "invalid_value");
        await Refuse((writes, ct) => writes.CreateFactAsync("military_service", null, new FactTypeFields(Rank: new string('x', 4001)), null, null, 0, null, ct), "invalid_text");

        WriteRejectedException refused = await Assert.ThrowsAsync<WriteRejectedException>(() => TestWrites.RunAsync(
            scope.ServiceProvider,
            actor,
            (writes, ct) => writes.CreateFactAsync("birth", null, new FactTypeFields(Rank: "Private"), null, null, 0, null, ct),
            ct));
        Assert.Equal("A birth fact takes no rank.", refused.Message);
    }

    [Fact]
    public async Task A_second_user_writes_to_records_the_first_user_created()
    {
        TestDatabase database = await postgres.CreateMigratedDatabaseAsync();
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using ServiceProvider provider = TestServices.Build(database.ConnectionString);
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        string id = Guid.NewGuid().ToString("N");
        Actor first = await TestActors.CreateAsync(scope.ServiceProvider, $"first-{id}", ct);
        Actor second = await TestActors.CreateAsync(scope.ServiceProvider, $"second-{id}", ct);
        Assert.NotEqual(first.UserId, second.UserId);

        Guid theirs = await TestTrees.AddPersonAsync(scope.ServiceProvider, first, "Ana", "female", ct);

        Guid child = Guid.Empty;
        Guid batchId = await TestWrites.RunAsync(
            scope.ServiceProvider,
            second,
            async (writes, ct) =>
            {
                child = await writes.CreatePersonAsync("male", null, ct);
                await writes.CreateRelationshipAsync(theirs, child, "birth", null, 0, null, ct);
            },
            ct);

        await using KapwaDbContext read = database.CreateDbContext();
        Relationship relationship = await read.Relationships.SingleAsync(ct);
        Assert.Equal(theirs, relationship.FromPersonId);
        Assert.Equal(child, relationship.ToPersonId);
        List<AuditEntry> audit = await read.AuditEntries.Where(a => a.BatchId == batchId).ToListAsync(ct);
        Assert.Equal(2, audit.Count);
        Assert.All(audit, a => Assert.Equal(second.UserId, a.ActorUserId));
    }
}
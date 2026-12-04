using Kapwa.Core;
using Kapwa.Core.Batches;
using Kapwa.Core.Model;
using Kapwa.Core.Reads;
using Kapwa.Core.Services;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Kapwa.Tests;

public class EditBatchTests(PostgresFixture postgres)
{
    [Fact]
    public async Task A_person_and_a_name_are_updated_as_versioned_audited_rows()
    {
        TestDatabase database = await postgres.CreateMigratedDatabaseAsync();
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using ServiceProvider provider = TestServices.Build(database.ConnectionString);
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        BatchExecutor executor = scope.ServiceProvider.GetRequiredService<BatchExecutor>();
        SearchService search = scope.ServiceProvider.GetRequiredService<SearchService>();
        Actor actor = await TestActors.CreateReadWriteAsync(scope.ServiceProvider, $"owner-{Guid.NewGuid():N}", ct);

        BatchResult created = await executor.ExecuteAsync(
            actor,
            new BatchRequest(
                [
                    new CreatePersonOperation("p", "male", "unknown"),
                    new CreatePersonNameOperation("n", new RecordRef(null, "p"), "Ana Reyes", 0),
                ]),
            ct);
        Guid personId = created.Results[0].RecordId;
        Guid nameId = created.Results[1].RecordId;

        BatchResult updated = await executor.ExecuteAsync(
            actor,
            new BatchRequest(
                [
                    new UpdatePersonOperation(null, new RecordRef(personId, null), "female", "deceased"),
                    new UpdatePersonNameOperation(null, new RecordRef(nameId, null), "Ána Réyes Cruz", 1),
                ]),
            ct);
        Assert.Equal(["person", "person_name"], updated.Results.Select(r => r.RecordType));
        Assert.All(updated.Results, r => Assert.Equal(2, r.Version));

        await using (KapwaDbContext read = database.CreateDbContext())
        {
            Person person = await read.Persons.SingleAsync(ct);
            Assert.Equal(("female", "deceased", 2), (person.Sex, person.LivingStatus, person.Version));
            PersonName name = await read.PersonNames.SingleAsync(ct);
            Assert.Equal(("Ána Réyes Cruz", 1, 2), (name.NameAsWritten, name.Order, name.Version));

            List<AuditEntry> audit = await read.AuditEntries.Where(a => a.BatchId == updated.BatchId).OrderBy(a => a.Sequence).ToListAsync(ct);
            Assert.All(audit, a => Assert.Equal(AuditOperationType.Update, a.OperationType));
            Assert.Contains("male", audit[0].Before);
            Assert.Contains("female", audit[0].After);
            Assert.Contains("Ana Reyes", audit[1].Before);
            Assert.Contains("Ána Réyes Cruz", audit[1].After);
        }

        SearchResult found = await search.SearchAsync(actor, "person", "reyes cruz", 10, ct);
        Assert.Equal([personId], found.Results.Select(h => h.Id));

        await BatchAssert.RejectedAsync(
            executor,
            actor,
            [new UpdatePersonOperation(null, new RecordRef(personId, null), "robot", "deceased")],
            "invalid_value",
            ct);
    }

    [Fact]
    public async Task A_deleted_record_is_hidden_and_audited_and_one_still_in_use_is_refused()
    {
        TestDatabase database = await postgres.CreateMigratedDatabaseAsync();
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using ServiceProvider provider = TestServices.Build(database.ConnectionString);
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        BatchExecutor executor = scope.ServiceProvider.GetRequiredService<BatchExecutor>();
        Actor actor = await TestActors.CreateReadWriteAsync(scope.ServiceProvider, $"owner-{Guid.NewGuid():N}", ct);

        BatchResult created = await executor.ExecuteAsync(
            actor,
            new BatchRequest(
                [
                    new CreatePersonOperation("p", "male", "unknown"),
                    new CreatePersonNameOperation("n", new RecordRef(null, "p"), "Ana Reyes", 0),
                ]),
            ct);
        Guid personId = created.Results[0].RecordId;
        Guid nameId = created.Results[1].RecordId;
        TestDb counts = new(database.ConnectionString);
        long[] before = await counts.CountRecordRowsAsync(ct, withAudit: true);

        await BatchAssert.RejectedAsync(
            executor,
            actor,
            [new DeleteRecordOperation(null, "person", new RecordRef(personId, null))],
            "record_in_use",
            ct);
        Assert.Equal(before, await counts.CountRecordRowsAsync(ct, withAudit: true));

        await BatchAssert.RejectedAsync(
            executor,
            actor,
            [new DeleteRecordOperation(null, "source", new RecordRef(personId, null))],
            "invalid_value",
            ct);

        BatchResult deleted = await executor.ExecuteAsync(
            actor,
            new BatchRequest(
                [
                    new DeleteRecordOperation(null, "person_name", new RecordRef(nameId, null)),
                    new DeleteRecordOperation(null, "person", new RecordRef(personId, null)),
                ]),
            ct);
        Assert.All(deleted.Results, r => Assert.Equal(2, r.Version));

        await using KapwaDbContext read = database.CreateDbContext();
        Assert.Empty(await read.Persons.ToListAsync(ct));
        Assert.Empty(await read.PersonNames.ToListAsync(ct));
        Person person = await read.Persons.IgnoreQueryFilters([QueryFilterNames.SoftDelete]).SingleAsync(ct);
        PersonName name = await read.PersonNames.IgnoreQueryFilters([QueryFilterNames.SoftDelete]).SingleAsync(ct);
        Assert.NotNull(person.DeletedAt);
        Assert.NotNull(name.DeletedAt);
        Assert.Equal((2, 2), (person.Version, name.Version));

        List<AuditEntry> audit = await read.AuditEntries.Where(a => a.BatchId == deleted.BatchId).OrderBy(a => a.Sequence).ToListAsync(ct);
        Assert.All(audit, a => Assert.Equal(AuditOperationType.Delete, a.OperationType));
        Assert.Contains("Ana Reyes", audit[0].Before);
        Assert.Contains("deletedAt", audit[1].After);
    }

    [Fact]
    public async Task An_unlinked_citation_name_keeps_its_text_and_is_audited_as_unlink()
    {
        TestDatabase database = await postgres.CreateMigratedDatabaseAsync();
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using ServiceProvider provider = TestServices.Build(database.ConnectionString);
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        BatchExecutor executor = scope.ServiceProvider.GetRequiredService<BatchExecutor>();
        Actor actor = await TestActors.CreateReadWriteAsync(scope.ServiceProvider, $"owner-{Guid.NewGuid():N}", ct);

        BatchResult created = await executor.ExecuteAsync(
            actor,
            new BatchRequest(
                [
                    new CreateSourceOperation("s", "Register"),
                    new CreateCitationOperation("c", new RecordRef(null, "s"), null, null, null, "1", "2", "3", null, null),
                    new CreatePersonOperation("p", "male", "unknown"),
                    new CreateCitationNameOperation("e", new RecordRef(null, "c"), 0, "Ana Reyes", null),
                    new LinkCitationNameOperation(null, new RecordRef(null, "e"), new RecordRef(null, "p")),
                ]),
            ct);
        Guid citationNameId = created.Results[3].RecordId;
        Guid personId = created.Results[2].RecordId;

        BatchResult unlinked = await executor.ExecuteAsync(
            actor,
            new BatchRequest([new UnlinkCitationNameOperation(null, new RecordRef(citationNameId, null))]),
            ct);
        Assert.Equal(3, unlinked.Results[0].Version);

        await using (KapwaDbContext read = database.CreateDbContext())
        {
            CitationName citationName = await read.CitationNames.SingleAsync(ct);
            Assert.Null(citationName.PersonId);
            Assert.Equal("Ana Reyes", citationName.NameAsWritten);
            AuditEntry audit = await read.AuditEntries.SingleAsync(a => a.BatchId == unlinked.BatchId, ct);
            Assert.Equal(AuditOperationType.Unlink, audit.OperationType);
            Assert.Contains(personId.ToString(), audit.Before);
        }

        await BatchAssert.RejectedAsync(
            executor,
            actor,
            [new UnlinkCitationNameOperation(null, new RecordRef(citationNameId, null))],
            "not_linked",
            ct);
    }
}

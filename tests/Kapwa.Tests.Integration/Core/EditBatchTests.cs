using Kapwa.Core;
using Kapwa.Core.Model;
using Kapwa.Core.Reads;
using Kapwa.Core.Services;
using Kapwa.Core.Writes;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Kapwa.Tests.Integration.Core;

public class EditBatchTests(PostgresFixture postgres)
{
    [Fact]
    public async Task A_person_and_a_name_are_updated_as_versioned_audited_rows()
    {
        TestDatabase database = await postgres.CreateMigratedDatabaseAsync();
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using ServiceProvider provider = TestServices.Build(database.ConnectionString);
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        SearchService search = scope.ServiceProvider.GetRequiredService<SearchService>();
        Actor actor = await TestActors.CreateAsync(scope.ServiceProvider, $"owner-{Guid.NewGuid():N}", ct);

        Guid personId = Guid.Empty;
        Guid nameId = Guid.Empty;
        await TestWrites.RunAsync(
            scope.ServiceProvider,
            actor,
            async (writes, ct) =>
            {
                personId = await writes.CreatePersonAsync("male", null, ct);
                nameId = await writes.CreatePersonNameAsync(personId, "Ana Reyes", 0, null, null, ct);
            },
            ct);

        Guid updatedBatchId = await TestWrites.RunAsync(
            scope.ServiceProvider,
            actor,
            async (writes, ct) =>
            {
                await writes.UpdatePersonAsync(personId, "female", null, ct);
                await writes.UpdatePersonNameAsync(nameId, "Ána Réyes Cruz", 1, null, null, ct);
            },
            ct);

        await using (KapwaDbContext read = database.CreateDbContext())
        {
            Person person = await read.Persons.SingleAsync(ct);
            Assert.Equal(("female", 2), (person.Sex, person.Version));
            PersonName name = await read.PersonNames.SingleAsync(ct);
            Assert.Equal(("Ána Réyes Cruz", 1, 2), (name.NameAsWritten, name.Order, name.Version));

            List<AuditEntry> audit = await read.AuditEntries.Where(a => a.BatchId == updatedBatchId).OrderBy(a => a.Sequence).ToListAsync(ct);
            Assert.All(audit, a => Assert.Equal(AuditOperationType.Update, a.OperationType));
            Assert.Contains("male", audit[0].Before);
            Assert.Contains("female", audit[0].After);
            Assert.Contains("Ana Reyes", audit[1].Before);
            Assert.Contains("Ána Réyes Cruz", audit[1].After);
        }

        SearchResult found = await search.SearchAsync(actor, "person", "reyes cruz", 10, ct);
        Assert.Equal([personId], found.Results.Select(h => h.Id));

        await WriteAssert.RejectedAsync(
            scope.ServiceProvider,
            actor,
            (writes, ct) => writes.UpdatePersonAsync(personId, "robot", null, ct),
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
        Actor actor = await TestActors.CreateAsync(scope.ServiceProvider, $"owner-{Guid.NewGuid():N}", ct);

        Guid personId = Guid.Empty;
        Guid nameId = Guid.Empty;
        await TestWrites.RunAsync(
            scope.ServiceProvider,
            actor,
            async (writes, ct) =>
            {
                personId = await writes.CreatePersonAsync("male", null, ct);
                nameId = await writes.CreatePersonNameAsync(personId, "Ana Reyes", 0, null, null, ct);
            },
            ct);
        TestDb counts = new(database.ConnectionString);
        long[] before = await counts.CountRecordRowsAsync(ct, withAudit: true);

        await WriteAssert.RejectedAsync(
            scope.ServiceProvider,
            actor,
            (writes, ct) => writes.DeleteAsync("person", personId, ct),
            "record_in_use",
            ct);
        Assert.Equal(before, await counts.CountRecordRowsAsync(ct, withAudit: true));

        await WriteAssert.RejectedAsync(
            scope.ServiceProvider,
            actor,
            (writes, ct) => writes.DeleteAsync("instance_setting", personId, ct),
            "invalid_value",
            ct);

        Guid deletedBatchId = await TestWrites.RunAsync(
            scope.ServiceProvider,
            actor,
            async (writes, ct) =>
            {
                await writes.DeleteAsync("person_name", nameId, ct);
                await writes.DeleteAsync("person", personId, ct);
            },
            ct);

        await using KapwaDbContext read = database.CreateDbContext();
        Assert.Empty(await read.Persons.ToListAsync(ct));
        Assert.Empty(await read.PersonNames.ToListAsync(ct));
        Person person = await read.Persons.IgnoreQueryFilters([QueryFilterNames.SoftDelete]).SingleAsync(ct);
        PersonName name = await read.PersonNames.IgnoreQueryFilters([QueryFilterNames.SoftDelete]).SingleAsync(ct);
        Assert.NotNull(person.DeletedAt);
        Assert.NotNull(name.DeletedAt);
        Assert.Equal((2, 2), (person.Version, name.Version));

        List<AuditEntry> audit = await read.AuditEntries.Where(a => a.BatchId == deletedBatchId).OrderBy(a => a.Sequence).ToListAsync(ct);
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
        Actor actor = await TestActors.CreateAsync(scope.ServiceProvider, $"owner-{Guid.NewGuid():N}", ct);

        Guid citationNameId = Guid.Empty;
        Guid personId = Guid.Empty;
        await TestWrites.RunAsync(
            scope.ServiceProvider,
            actor,
            async (writes, ct) =>
            {
                Guid sourceId = await writes.CreateSourceAsync("Register", null, null, ct);
                Guid citationId = await writes.CreateCitationAsync(sourceId, new CitationValues("no. 1", null, null, null), ct);
                personId = await writes.CreatePersonAsync("male", null, ct);
                citationNameId = await writes.CreateCitationNameAsync(citationId, 0, "Ana Reyes", null, null, null, ct);
                await writes.LinkCitationNameAsync(citationNameId, personId, ct);
            },
            ct);

        Guid unlinkedBatchId = await TestWrites.RunAsync(
            scope.ServiceProvider,
            actor,
            (writes, ct) => writes.UnlinkCitationNameAsync(citationNameId, ct),
            ct);

        await using (KapwaDbContext read = database.CreateDbContext())
        {
            CitationName citationName = await read.CitationNames.SingleAsync(ct);
            Assert.Null(citationName.PersonId);
            Assert.Equal("Ana Reyes", citationName.NameAsWritten);
            Assert.Equal(3, citationName.Version);
            AuditEntry audit = await read.AuditEntries.SingleAsync(a => a.BatchId == unlinkedBatchId, ct);
            Assert.Equal(AuditOperationType.Unlink, audit.OperationType);
            Assert.Contains(personId.ToString(), audit.Before);
        }

        await WriteAssert.RejectedAsync(
            scope.ServiceProvider,
            actor,
            (writes, ct) => writes.UnlinkCitationNameAsync(citationNameId, ct),
            "not_linked",
            ct);
    }
}
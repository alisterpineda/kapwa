using Kapwa.Core;
using Kapwa.Core.Batches;
using Kapwa.Core.Model;
using Kapwa.Core.Services;

using System.Text.Json;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Kapwa.Tests;

public class EvidenceBatchTests(PostgresFixture postgres)
{
    [Fact]
    public void A_batch_names_its_operations_on_a_name_after_the_citation_name()
    {
        RecordRef name = new(Guid.NewGuid(), null);
        BatchOperation[] operations =
        [
            new CreateCitationNameOperation(null, new RecordRef(Guid.NewGuid(), null), 0, "Ana", null),
            new UpdateCitationNameOperation(null, name, "Ana", null),
            new LinkCitationNameOperation(null, name, new RecordRef(Guid.NewGuid(), null)),
            new UnlinkCitationNameOperation(null, name),
        ];

        string[] types = [.. operations.Select(o => JsonDocument.Parse(JsonSerializer.Serialize<BatchOperation>(o)).RootElement.GetProperty("type").GetString()!)];

        Assert.Equal(["citation_name.create", "citation_name.update", "citation_name.link", "citation_name.unlink"], types);
    }

    [Fact]
    public async Task Citation_names_are_written_updated_and_linked_as_versioned_audited_rows()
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
                    new CreatePersonOperation("p", "male", "unknown"),
                    new CreateCitationNameOperation("n0", new RecordRef(null, "c"), 0, "Pedro", "the groom", null),
                    new CreateCitationNameOperation("n1", new RecordRef(null, "c"), 1, "Ana", null, new RecordRef(null, "p")),
                ]),
            ct);

        Guid personId = first.Results[2].RecordId;
        Guid unlinked = first.Results[3].RecordId;
        Guid linked = first.Results[4].RecordId;
        Assert.Equal(["citation_name", "citation_name"], first.Results.Skip(3).Select(r => r.RecordType));

        BatchResult second = await executor.ExecuteAsync(
            actor,
            new BatchRequest(
                [
                    new UpdateCitationNameOperation(null, new RecordRef(unlinked, null), "Pedro Cruz", "the groom, a widower"),
                    new LinkCitationNameOperation(null, new RecordRef(unlinked, null), new RecordRef(personId, null)),
                ]),
            ct);
        Assert.Equal([2, 3], second.Results.Select(r => r.Version));

        await using (KapwaDbContext read = database.CreateDbContext())
        {
            List<CitationName> names = await read.CitationNames.OrderBy(n => n.Position).ToListAsync(ct);
            Assert.Equal(
                [("Pedro Cruz", "the groom, a widower", personId, 3), ("Ana", null, personId, 1)],
                names.Select(n => (n.NameAsWritten, n.Description, n.PersonId, n.Version)));
            Assert.Equal(first.Results[1].RecordId, names[0].CitationId);

            List<AuditEntry> created = await read.AuditEntries.Where(a => a.BatchId == first.BatchId && a.RecordType == "citation_name").ToListAsync(ct);
            Assert.Equal(2, created.Count);
            Assert.All(created, a => Assert.Equal(AuditOperationType.Create, a.OperationType));

            List<AuditEntry> changed = await read.AuditEntries.Where(a => a.BatchId == second.BatchId).OrderBy(a => a.Sequence).ToListAsync(ct);
            Assert.Equal([AuditOperationType.Update, AuditOperationType.Link], changed.Select(a => a.OperationType));
            Assert.Contains("\"Pedro\"", changed[0].Before);
            Assert.Contains("Pedro Cruz", changed[0].After);
            Assert.Contains("\"personId\": null", changed[1].Before);
            Assert.Contains(personId.ToString(), changed[1].After);
        }

        await BatchAssert.RejectedAsync(
            executor,
            actor,
            [new LinkCitationNameOperation(null, new RecordRef(unlinked, null), new RecordRef(personId, null))],
            "already_linked",
            ct);
        await BatchAssert.RejectedAsync(
            executor,
            actor,
            [new LinkCitationNameOperation(null, new RecordRef(linked, null), new RecordRef(personId, null))],
            "already_linked",
            ct);
        await BatchAssert.RejectedAsync(
            executor,
            actor,
            [new CreateCitationNameOperation(null, new RecordRef(first.Results[1].RecordId, null), -1, null, null, null)],
            "invalid_value",
            ct);
        await BatchAssert.RejectedAsync(
            executor,
            actor,
            [new UpdateCitationNameOperation(null, new RecordRef(linked, null), new string('x', 513), null)],
            "invalid_text",
            ct);
    }

    [Fact]
    public async Task A_citation_name_keeps_search_text_that_follows_its_spelling()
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
                    new CreateSourceOperation("s", $"Register {id}"),
                    new CreateCitationOperation("c", new RecordRef(null, "s"), null, null, null, "1", "F", "1", null, null),
                    new CreateCitationNameOperation("n0", new RecordRef(null, "c"), 0, "José  ALAGÓN", null, null),
                    new CreateCitationNameOperation("n1", new RecordRef(null, "c"), 1, null, "the godmother", null),
                ]),
            ct);
        Guid written = created.Results[2].RecordId;
        Guid unwritten = created.Results[3].RecordId;

        async Task<(string?, string)> ReadAsync(Guid citationName)
        {
            await using KapwaDbContext read = database.CreateDbContext();
            CitationName row = await read.CitationNames.SingleAsync(n => n.Id == citationName, ct);
            return (row.NameAsWritten, row.SearchText);
        }

        Assert.Equal(("José  ALAGÓN", "jose alagon"), await ReadAsync(written));
        Assert.Equal((null, ""), await ReadAsync(unwritten));

        await executor.ExecuteAsync(
            actor,
            new BatchRequest([new UpdateCitationNameOperation(null, new RecordRef(written, null), "Josefa", null)]),
            ct);
        Assert.Equal(("Josefa", "josefa"), await ReadAsync(written));
    }

    [Fact]
    public async Task A_citation_name_is_stored_when_its_search_text_is_longer_than_the_name()
    {
        TestDatabase database = await postgres.CreateMigratedDatabaseAsync();
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using ServiceProvider provider = TestServices.Build(database.ConnectionString);
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        BatchExecutor executor = scope.ServiceProvider.GetRequiredService<BatchExecutor>();
        string id = Guid.NewGuid().ToString("N");
        Actor actor = await TestActors.CreateReadWriteAsync(scope.ServiceProvider, $"owner-{id}", ct);

        // Normalising takes each Hangul syllable apart, so the search text of a name the limit allows runs past it.
        string name = new('한', 300);
        BatchResult created = await executor.ExecuteAsync(
            actor,
            new BatchRequest(
                [
                    new CreateSourceOperation("s", $"Register {id}"),
                    new CreateCitationOperation("c", new RecordRef(null, "s"), null, null, null, "1", "F", "1", null, null),
                    new CreateCitationNameOperation("n0", new RecordRef(null, "c"), 0, name, null, null),
                ]),
            ct);

        await using KapwaDbContext read = database.CreateDbContext();
        CitationName row = await read.CitationNames.SingleAsync(n => n.Id == created.Results[2].RecordId, ct);
        Assert.Equal(name, row.NameAsWritten);
        Assert.True(row.SearchText.Length > TextLimits.Short);
    }

    [Fact]
    public async Task Source_and_citation_operations_write_versioned_audited_rows_and_refuse_a_duplicate_citation()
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
                    new CreateCitationOperation(null, new RecordRef(null, "s"), null, "84", null, "461", "F", "113", null, null),
                ]),
            ct);

        Assert.Equal(["source", "citation"], first.Results.Select(r => r.RecordType));
        Assert.All(first.Results, r => Assert.Equal(1, r.Version));

        Guid sourceId = first.Results[0].RecordId;
        await using (KapwaDbContext read = database.CreateDbContext())
        {
            Source source = await read.Sources.SingleAsync(ct);
            Citation citation = await read.Citations.SingleAsync(ct);
            Assert.Equal(1, source.Version);
            Assert.Equal(1, citation.Version);
            Assert.Equal(sourceId, citation.SourceId);

            List<AuditEntry> audit = await read.AuditEntries.Where(a => a.BatchId == first.BatchId).OrderBy(a => a.Sequence).ToListAsync(ct);
            Assert.Equal([0, 1], audit.Select(a => a.Sequence));
            Assert.All(audit, a =>
            {
                Assert.Equal(AuditOperationType.Create, a.OperationType);
                Assert.Null(a.Before);
            });
            Assert.Contains($"Register {id}", audit[0].After);
            Assert.Contains("461", audit[1].After);
        }

        BatchOperation Citation(string citation, string? film = "F", string? image = "113", RecordRef? source = null) =>
            new CreateCitationOperation(null, source ?? new RecordRef(sourceId, null), null, null, null, citation, film, image, null, null);

        await BatchAssert.RejectedAsync(executor, actor, [Citation("461")], "citation_exists", ct);

        BatchResult other = await executor.ExecuteAsync(actor, new BatchRequest([Citation("462")]), ct);
        Assert.Equal("citation", other.Results[0].RecordType);

        await BatchAssert.RejectedAsync(executor, actor, [Citation("464", film: null)], "natural_key_required", ct);
        await BatchAssert.RejectedAsync(executor, actor, [Citation("465", source: new RecordRef(Guid.NewGuid(), null))], "record_not_found", ct);

        CreateCitationOperation named = new("c", new RecordRef(sourceId, null), null, null, null, "463", "F", "113", null, null);
        await BatchAssert.RejectedAsync(executor, actor, [named, Citation("466", source: new RecordRef(null, "c"))], "invalid_ref", ct);

        await BatchAssert.RejectedAsync(executor, actor, [new CreateSourceOperation(null, "Bad\0title")], "invalid_text", ct);
        await BatchAssert.RejectedAsync(executor, actor, [new CreateSourceOperation("a\0b", "Fine title")], "invalid_text", ct);

        string queued = $"Q-{id}";
        await BatchAssert.RejectedAsync(
            executor,
            actor,
            [new CreateSourceOperation(null, queued), Citation("467", source: new RecordRef(Guid.NewGuid(), null))],
            "record_not_found",
            ct);

        await using (KapwaDbContext read = database.CreateDbContext())
        {
            Assert.Equal(0, await read.Sources.CountAsync(s => s.Title == queued, ct));
            Assert.Equal(2, await read.Citations.CountAsync(ct));
        }
    }

    [Fact]
    public async Task Update_operations_raise_the_version_and_audit_the_values_before_and_after()
    {
        TestDatabase database = await postgres.CreateMigratedDatabaseAsync();
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using ServiceProvider provider = TestServices.Build(database.ConnectionString);
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        BatchExecutor executor = scope.ServiceProvider.GetRequiredService<BatchExecutor>();
        string id = Guid.NewGuid().ToString("N");
        Actor actor = await TestActors.CreateReadWriteAsync(scope.ServiceProvider, $"owner-{id}", ct);

        static RecordRef Ref(string name) => new(null, name);
        static RecordRef Id(Guid value) => new(value, null);

        BatchResult created = await executor.ExecuteAsync(
            actor,
            new BatchRequest(
                [
                    new CreateSourceOperation("s", $"Register {id}"),
                    new CreateCitationOperation("c1", Ref("s"), null, "84", null, "1", "F", "1", null, null),
                    new CreateCitationOperation("c2", Ref("s"), null, null, null, "2", "F", "1", null, null),
                ]),
            ct);
        Guid Made(string name) => created.Results.Single(r => r.Ref == name).RecordId;
        Guid sourceId = Made("s");
        Guid citationId = Made("c1");
        Guid secondCitationId = Made("c2");

        string newTitle = $"Registro Nuevo Ñandú {id}";
        BatchResult updated = await executor.ExecuteAsync(
            actor,
            new BatchRequest(
                [
                    new UpdateSourceOperation(null, Id(sourceId), newTitle),
                    new UpdateCitationOperation(null, Id(citationId), null, "85", null, "1", "F", "1", null, null),
                ]),
            ct);

        Guid[] updatedIds = [sourceId, citationId];
        Assert.Equal(updatedIds, updated.Results.Select(r => r.RecordId));
        Assert.All(updated.Results, r => Assert.Equal(2, r.Version));

        await using (KapwaDbContext read = database.CreateDbContext())
        {
            Source source = await read.Sources.SingleAsync(ct);
            Assert.Equal((2, newTitle, TextNormalizer.Normalize(newTitle)), (source.Version, source.Title, source.SearchText));
            Assert.Equal((2, "85"), ((await read.Citations.SingleAsync(c => c.Id == citationId, ct)) is { } c ? (c.Version, c.Folio) : default));

            List<AuditEntry> audit = await read.AuditEntries.Where(a => a.BatchId == updated.BatchId).OrderBy(a => a.Sequence).ToListAsync(ct);
            Assert.Equal(updatedIds, audit.Select(a => a.RecordId));
            Assert.Equal(["source", "citation"], audit.Select(a => a.RecordType));
            Assert.All(audit, a =>
            {
                Assert.Equal(AuditOperationType.Update, a.OperationType);
                Assert.Equal(2, a.VersionAfter);
            });

            Assert.Contains($"Register {id}", audit[0].Before);
            Assert.Contains("Ñandú", audit[0].After);
            Assert.Contains("\"84\"", audit[1].Before);
            Assert.Contains("\"85\"", audit[1].After);
        }

        Task Refuse(string code, params BatchOperation[] operations) =>
            BatchAssert.RejectedAsync(executor, actor, operations, code, ct);

        // An update whose values equal the row's is still applied.
        BatchResult same = await executor.ExecuteAsync(
            actor,
            new BatchRequest([new UpdateCitationOperation(null, Id(citationId), null, "85", null, "1", "F", "1", null, null)]),
            ct);
        Assert.Equal(3, Assert.Single(same.Results).Version);

        await Refuse("citation_exists", new UpdateCitationOperation(null, Id(secondCitationId), null, null, null, "1", "F", "1", null, null));

        await using KapwaDbContext after = database.CreateDbContext();
        Assert.Equal(1, (await after.Citations.SingleAsync(c => c.Id == secondCitationId, ct)).Version);
    }
}
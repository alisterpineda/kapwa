using System.Text.Json;

using Kapwa.Core;
using Kapwa.Core.Batches;
using Kapwa.Core.Model;
using Kapwa.Core.Services;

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
        Actor actor = await TestActors.CreateAsync(scope.ServiceProvider, $"owner-{id}", ct);

        BatchResult first = await executor.ExecuteAsync(
            actor,
            new BatchRequest(
                [
                    new CreateSourceOperation("s", $"Register {id}"),
                    new CreateCitationOperation("c", new RecordRef(null, "s"), "no. 1"),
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
                names.Select(n => (n.NameAsWritten, n.Notes, n.PersonId, n.Version)));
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
        Actor actor = await TestActors.CreateAsync(scope.ServiceProvider, $"owner-{id}", ct);

        BatchResult created = await executor.ExecuteAsync(
            actor,
            new BatchRequest(
                [
                    new CreateSourceOperation("s", $"Register {id}"),
                    new CreateCitationOperation("c", new RecordRef(null, "s"), "no. 1"),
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
        Actor actor = await TestActors.CreateAsync(scope.ServiceProvider, $"owner-{id}", ct);

        // Normalising takes each Hangul syllable apart, so the search text of a name the limit allows runs past it.
        string name = new('한', 300);
        BatchResult created = await executor.ExecuteAsync(
            actor,
            new BatchRequest(
                [
                    new CreateSourceOperation("s", $"Register {id}"),
                    new CreateCitationOperation("c", new RecordRef(null, "s"), "no. 1"),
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
        Actor actor = await TestActors.CreateAsync(scope.ServiceProvider, $"owner-{id}", ct);

        BatchResult first = await executor.ExecuteAsync(
            actor,
            new BatchRequest(
                [
                    new CreateSourceOperation("s", $"Register {id}"),
                    new CreateCitationOperation(null, new RecordRef(null, "s"), "f. 84, no. 461"),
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

        BatchOperation Citation(string locator, RecordRef? source = null) =>
            new CreateCitationOperation(null, source ?? new RecordRef(sourceId, null), locator);

        BatchResult repeated = await executor.ExecuteAsync(actor, new BatchRequest([Citation("no. 461")]), ct);
        Assert.Equal("citation", repeated.Results[0].RecordType);

        BatchResult other = await executor.ExecuteAsync(actor, new BatchRequest([Citation("no. 462")]), ct);
        Assert.Equal("citation", other.Results[0].RecordType);

        BatchResult keyless = await executor.ExecuteAsync(actor, new BatchRequest([Citation("no. 464")]), ct);
        Assert.Equal("citation", keyless.Results[0].RecordType);
        await BatchAssert.RejectedAsync(executor, actor, [Citation("no. 465", source: new RecordRef(Guid.NewGuid(), null))], "record_not_found", ct);

        CreateCitationOperation named = new("c", new RecordRef(sourceId, null), "no. 463");
        await BatchAssert.RejectedAsync(executor, actor, [named, Citation("no. 466", source: new RecordRef(null, "c"))], "invalid_ref", ct);

        await BatchAssert.RejectedAsync(executor, actor, [new CreateSourceOperation(null, "Bad\0title")], "invalid_text", ct);
        await BatchAssert.RejectedAsync(executor, actor, [new CreateSourceOperation("a\0b", "Fine title")], "invalid_text", ct);

        string queued = $"Q-{id}";
        await BatchAssert.RejectedAsync(
            executor,
            actor,
            [new CreateSourceOperation(null, queued), Citation("no. 467", source: new RecordRef(Guid.NewGuid(), null))],
            "record_not_found",
            ct);

        await using (KapwaDbContext read = database.CreateDbContext())
        {
            Assert.Equal(0, await read.Sources.CountAsync(s => s.Title == queued, ct));
            Assert.Equal(4, await read.Citations.CountAsync(ct));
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
        Actor actor = await TestActors.CreateAsync(scope.ServiceProvider, $"owner-{id}", ct);

        static RecordRef Ref(string name) => new(null, name);
        static RecordRef Id(Guid value) => new(value, null);

        BatchResult created = await executor.ExecuteAsync(
            actor,
            new BatchRequest(
                [
                    new CreateSourceOperation("s", $"Register {id}"),
                    new CreateCitationOperation("c1", Ref("s"), "f. 84, no. 1"),
                    new CreateCitationOperation("c2", Ref("s"), "no. 2"),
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
                    new UpdateCitationOperation(null, Id(citationId), "f. 85, no. 1"),
                ]),
            ct);

        Guid[] updatedIds = [sourceId, citationId];
        Assert.Equal(updatedIds, updated.Results.Select(r => r.RecordId));
        Assert.All(updated.Results, r => Assert.Equal(2, r.Version));

        await using (KapwaDbContext read = database.CreateDbContext())
        {
            Source source = await read.Sources.SingleAsync(ct);
            Assert.Equal((2, newTitle, TextNormalizer.Normalize(newTitle)), (source.Version, source.Title, source.SearchText));
            Assert.Equal((2, "f. 85, no. 1"), ((await read.Citations.SingleAsync(c => c.Id == citationId, ct)) is { } c ? (c.Version, c.Locator) : default));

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
            Assert.Contains("f. 84, no. 1", audit[1].Before);
            Assert.Contains("f. 85, no. 1", audit[1].After);
        }

        // An update whose values equal the row's is still applied.
        BatchResult same = await executor.ExecuteAsync(
            actor,
            new BatchRequest([new UpdateCitationOperation(null, Id(citationId), "f. 85, no. 1")]),
            ct);
        Assert.Equal(3, Assert.Single(same.Results).Version);

        BatchResult moved = await executor.ExecuteAsync(
            actor,
            new BatchRequest([new UpdateCitationOperation(null, Id(secondCitationId), "no. 1")]),
            ct);
        Assert.Equal(2, Assert.Single(moved.Results).Version);

        await using KapwaDbContext after = database.CreateDbContext();
        Assert.Equal(2, (await after.Citations.SingleAsync(c => c.Id == secondCitationId, ct)).Version);
    }

    [Fact]
    public async Task A_holding_joins_a_source_to_a_repository_once_and_its_note_can_change()
    {
        TestDatabase database = await postgres.CreateMigratedDatabaseAsync();
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using ServiceProvider provider = TestServices.Build(database.ConnectionString);
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        BatchExecutor executor = scope.ServiceProvider.GetRequiredService<BatchExecutor>();
        string id = Guid.NewGuid().ToString("N");
        Actor actor = await TestActors.CreateAsync(scope.ServiceProvider, $"owner-{id}", ct);
        static RecordRef Ref(string name) => new(null, name);
        static RecordRef Id(Guid value) => new(value, null);

        BatchResult first = await executor.ExecuteAsync(
            actor,
            new BatchRequest(
                [
                    new CreateSourceOperation("s", $"Register {id}"),
                    new CreateRepositoryOperation("r1", "FamilySearch"),
                    new CreateRepositoryOperation("r2", "Parish archive"),
                    new CreateHoldingOperation("h", Ref("s"), Ref("r1"), "film 007768837"),
                ]),
            ct);
        Guid sourceId = first.Results[0].RecordId;
        Guid firstRepository = first.Results[1].RecordId;
        Guid secondRepository = first.Results[2].RecordId;
        Guid holdingId = first.Results[3].RecordId;
        Assert.Equal("holding", first.Results[3].RecordType);

        await using (KapwaDbContext read = database.CreateDbContext())
        {
            Holding holding = await read.Holdings.SingleAsync(ct);
            Assert.Equal((holdingId, sourceId, firstRepository, "film 007768837", 1), (holding.Id, holding.SourceId, holding.RepositoryId, holding.Note, holding.Version));
            AuditEntry audit = await read.AuditEntries.SingleAsync(a => a.BatchId == first.BatchId && a.RecordType == "holding", ct);
            Assert.Equal(AuditOperationType.Create, audit.OperationType);
            Assert.Equal(holdingId, audit.RecordId);
            Assert.Contains("film 007768837", audit.After);
        }

        BatchResult updated = await executor.ExecuteAsync(
            actor,
            new BatchRequest([new UpdateHoldingOperation(null, Id(holdingId), "digital copy")]),
            ct);
        Assert.Equal(2, Assert.Single(updated.Results).Version);
        await using (KapwaDbContext read = database.CreateDbContext())
        {
            Assert.Equal("digital copy", (await read.Holdings.SingleAsync(ct)).Note);
            AuditEntry audit = await read.AuditEntries.SingleAsync(a => a.BatchId == updated.BatchId, ct);
            Assert.Equal(AuditOperationType.Update, audit.OperationType);
            Assert.Contains("film 007768837", audit.Before);
            Assert.Contains("digital copy", audit.After);
        }

        await BatchAssert.RejectedAsync(executor, actor, [new CreateHoldingOperation(null, Id(sourceId), Id(firstRepository))], "holding_exists", ct);
        await BatchAssert.RejectedAsync(executor, actor, [new CreateHoldingOperation(null, Id(sourceId), Id(secondRepository), new string('x', TextLimits.Notes + 1))], "invalid_text", ct);
        await BatchAssert.RejectedAsync(executor, actor, [new UpdateHoldingOperation(null, Id(holdingId), "bad\0note")], "invalid_text", ct);

        BatchResult other = await executor.ExecuteAsync(
            actor,
            new BatchRequest([new CreateHoldingOperation(null, Id(sourceId), Id(secondRepository))]),
            ct);
        Assert.Equal("holding", Assert.Single(other.Results).RecordType);
        await using KapwaDbContext after = database.CreateDbContext();
        Assert.Equal(2, await after.Holdings.CountAsync(ct));
    }

    [Fact]
    public async Task A_holding_and_a_repository_each_keep_a_url_that_an_update_changes_or_clears()
    {
        TestDatabase database = await postgres.CreateMigratedDatabaseAsync();
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using ServiceProvider provider = TestServices.Build(database.ConnectionString);
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        BatchExecutor executor = scope.ServiceProvider.GetRequiredService<BatchExecutor>();
        string id = Guid.NewGuid().ToString("N");
        Actor actor = await TestActors.CreateAsync(scope.ServiceProvider, $"owner-{id}", ct);
        static RecordRef Ref(string name) => new(null, name);
        static RecordRef Id(Guid value) => new(value, null);

        BatchResult created = await executor.ExecuteAsync(
            actor,
            new BatchRequest(
                [
                    new CreateSourceOperation("s", $"Register {id}"),
                    new CreateRepositoryOperation("r", "FamilySearch", null, "https://archive.example/"),
                    new CreateHoldingOperation("h", Ref("s"), Ref("r"), "film 1", "https://example.org/catalog/1"),
                ]),
            ct);
        Guid repositoryId = created.Results[1].RecordId;
        Guid holdingId = created.Results[2].RecordId;

        await using (KapwaDbContext read = database.CreateDbContext())
        {
            Assert.Equal("https://archive.example/", (await read.Repositories.SingleAsync(ct)).Url);
            Holding holding = await read.Holdings.SingleAsync(ct);
            Assert.Equal(("film 1", "https://example.org/catalog/1"), (holding.Note, holding.Url));
            AuditEntry repositoryAudit = await read.AuditEntries.SingleAsync(a => a.BatchId == created.BatchId && a.RecordType == "repository", ct);
            Assert.Contains("https://archive.example/", repositoryAudit.After);
            AuditEntry holdingAudit = await read.AuditEntries.SingleAsync(a => a.BatchId == created.BatchId && a.RecordType == "holding", ct);
            Assert.Contains("https://example.org/catalog/1", holdingAudit.After);
        }

        BatchResult changed = await executor.ExecuteAsync(
            actor,
            new BatchRequest([new UpdateHoldingOperation(null, Id(holdingId), "film 1", "https://example.org/catalog/2")]),
            ct);
        await using (KapwaDbContext read = database.CreateDbContext())
        {
            Holding holding = await read.Holdings.SingleAsync(ct);
            Assert.Equal(("film 1", "https://example.org/catalog/2"), (holding.Note, holding.Url));
            AuditEntry audit = await read.AuditEntries.SingleAsync(a => a.BatchId == changed.BatchId, ct);
            Assert.Contains("https://example.org/catalog/1", audit.Before);
            Assert.Contains("https://example.org/catalog/2", audit.After);
        }

        await executor.ExecuteAsync(
            actor,
            new BatchRequest(
                [
                    new UpdateHoldingOperation(null, Id(holdingId), "film 1"),
                    new UpdateRepositoryOperation(null, Id(repositoryId), "FamilySearch"),
                ]),
            ct);
        await using (KapwaDbContext read = database.CreateDbContext())
        {
            Assert.Null((await read.Holdings.SingleAsync(ct)).Url);
            Assert.Null((await read.Repositories.SingleAsync(ct)).Url);
        }

        string tooLong = new('x', TextLimits.Short + 1);
        Guid sourceId = created.Results[0].RecordId;
        await BatchAssert.RejectedAsync(executor, actor, [new CreateRepositoryOperation(null, "Parish archive", null, tooLong)], "invalid_text", ct);
        await BatchAssert.RejectedAsync(executor, actor, [new UpdateRepositoryOperation(null, Id(repositoryId), "FamilySearch", null, tooLong)], "invalid_text", ct);
        await BatchAssert.RejectedAsync(executor, actor, [new CreateHoldingOperation(null, Id(sourceId), Id(repositoryId), null, tooLong)], "invalid_text", ct);
        await BatchAssert.RejectedAsync(executor, actor, [new UpdateHoldingOperation(null, Id(holdingId), "film 1", tooLong)], "invalid_text", ct);
    }

    [Fact]
    public async Task A_repository_is_renamed_but_not_onto_the_name_of_another()
    {
        TestDatabase database = await postgres.CreateMigratedDatabaseAsync();
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using ServiceProvider provider = TestServices.Build(database.ConnectionString);
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        BatchExecutor executor = scope.ServiceProvider.GetRequiredService<BatchExecutor>();
        string id = Guid.NewGuid().ToString("N");
        Actor actor = await TestActors.CreateAsync(scope.ServiceProvider, $"owner-{id}", ct);
        static RecordRef Id(Guid value) => new(value, null);

        BatchResult made = await executor.ExecuteAsync(
            actor,
            new BatchRequest(
                [
                    new CreateRepositoryOperation(null, "Diocesan archive", "Bohol"),
                    new CreateRepositoryOperation(null, "FamilySearch"),
                ]),
            ct);
        Guid diocese = made.Results[0].RecordId;

        await using (KapwaDbContext read = database.CreateDbContext())
        {
            Assert.Equal("Bohol", (await read.Repositories.SingleAsync(r => r.Id == diocese, ct)).Notes);
        }

        BatchResult renamed = await executor.ExecuteAsync(
            actor,
            new BatchRequest([new UpdateRepositoryOperation(null, Id(diocese), "Archdiocesan Archive", "Tagbilaran")]),
            ct);
        Assert.Equal(2, Assert.Single(renamed.Results).Version);
        await using (KapwaDbContext read = database.CreateDbContext())
        {
            Repository repository = await read.Repositories.SingleAsync(r => r.Id == diocese, ct);
            Assert.Equal(("Archdiocesan Archive", "Tagbilaran", "archdiocesan archive"), (repository.Name, repository.Notes, repository.SearchText));
            AuditEntry audit = await read.AuditEntries.SingleAsync(a => a.BatchId == renamed.BatchId, ct);
            Assert.Contains("Diocesan archive", audit.Before);
            Assert.Contains("Archdiocesan Archive", audit.After);
        }

        await BatchAssert.RejectedAsync(executor, actor, [new UpdateRepositoryOperation(null, Id(diocese), "FamilySearch")], "repository_exists", ct);
        await BatchAssert.RejectedAsync(executor, actor, [new UpdateRepositoryOperation(null, Id(diocese), " ")], "invalid_text", ct);

        BatchResult same = await executor.ExecuteAsync(
            actor,
            new BatchRequest([new UpdateRepositoryOperation(null, Id(diocese), "Archdiocesan Archive", null)]),
            ct);
        Assert.Equal(3, Assert.Single(same.Results).Version);
    }

    [Fact]
    public async Task A_copy_is_written_on_a_holding_of_its_citation_s_source_and_audited()
    {
        TestDatabase database = await postgres.CreateMigratedDatabaseAsync();
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using ServiceProvider provider = TestServices.Build(database.ConnectionString);
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        BatchExecutor executor = scope.ServiceProvider.GetRequiredService<BatchExecutor>();
        CitationSaveService saves = scope.ServiceProvider.GetRequiredService<CitationSaveService>();
        string id = Guid.NewGuid().ToString("N");
        Actor actor = await TestActors.CreateAsync(scope.ServiceProvider, $"owner-{id}", ct);
        static RecordRef Id(Guid value) => new(value, null);
        static RecordRef Ref(string name) => new(null, name);

        BatchResult made = await executor.ExecuteAsync(
            actor,
            new BatchRequest(
                [
                    new CreateSourceOperation("s", $"Register {id}"),
                    new CreateSourceOperation("other", $"Other register {id}"),
                    new CreateRepositoryOperation("r", $"Parish archive {id}"),
                    new CreateRepositoryOperation("r2", $"Diocesan archive {id}"),
                    new CreateHoldingOperation("h", Ref("s"), Ref("r")),
                    new CreateHoldingOperation("h2", Ref("s"), Ref("r2")),
                    new CreateHoldingOperation("foreign", Ref("other"), Ref("r")),
                    new CreateCitationOperation("c", Ref("s"), "no. 1"),
                ]),
            ct);
        Guid Made(string name) => made.Results.Single(r => r.Ref == name).RecordId;
        Guid citationId = Made("c");
        Guid holdingId = Made("h");

        BatchResult created = await executor.ExecuteAsync(
            actor,
            new BatchRequest([new CreateCitationHoldingOperation(null, Id(citationId), Id(holdingId), "f. 4v", "https://parish.example/1")]),
            ct);
        Guid copyId = Assert.Single(created.Results).RecordId;
        Assert.Equal("citation_holding", created.Results[0].RecordType);
        Assert.Equal(1, created.Results[0].Version);

        await BatchAssert.RejectedAsync(executor, actor, [new CreateCitationHoldingOperation(null, Id(citationId), Id(Made("foreign")), null, null)], "holding_not_of_source", ct);
        await BatchAssert.RejectedAsync(executor, actor, [new CreateCitationHoldingOperation(null, Id(citationId), Id(holdingId), null, null)], "citation_holding_exists", ct);
        await BatchAssert.RejectedAsync(executor, actor, [new CreateCitationHoldingOperation(null, Id(citationId), Id(Made("h2")), new string('x', 513), null)], "invalid_text", ct);
        await BatchAssert.RejectedAsync(executor, actor, [new UpdateCitationHoldingOperation(null, Id(copyId), null, new string('x', 513))], "invalid_text", ct);

        BatchResult updated = await executor.ExecuteAsync(
            actor,
            new BatchRequest([new UpdateCitationHoldingOperation(null, Id(copyId), "f. 4v", "https://parish.example/2")]),
            ct);
        Assert.Equal(2, updated.Results[0].Version);

        await using (KapwaDbContext read = database.CreateDbContext())
        {
            CitationHolding copy = await read.CitationHoldings.SingleAsync(c => c.Id == copyId, ct);
            Assert.Equal(citationId, copy.CitationId);
            Assert.Equal(holdingId, copy.HoldingId);
            Assert.Equal("f. 4v", copy.Locator);
            Assert.Equal("https://parish.example/2", copy.Url);

            AuditEntry create = await read.AuditEntries.SingleAsync(a => a.BatchId == created.BatchId, ct);
            Assert.Equal(AuditOperationType.Create, create.OperationType);
            Assert.Equal("citation_holding", create.RecordType);
            Assert.Equal(1, create.VersionAfter);
            Assert.Contains("https://parish.example/1", create.After);

            AuditEntry update = await read.AuditEntries.SingleAsync(a => a.BatchId == updated.BatchId, ct);
            Assert.Equal(AuditOperationType.Update, update.OperationType);
            Assert.Contains("https://parish.example/1", update.Before);
            Assert.Contains("https://parish.example/2", update.After);
            Assert.Contains("f. 4v", update.Before);
            Assert.Contains("f. 4v", update.After);
        }

        await BatchAssert.RejectedAsync(executor, actor, [new DeleteRecordOperation(null, "citation", Id(citationId))], "record_in_use", ct);
        await BatchAssert.RejectedAsync(executor, actor, [new DeleteRecordOperation(null, "holding", Id(holdingId))], "record_in_use", ct);

        BatchResult mediaCreated = await executor.ExecuteAsync(
            actor,
            new BatchRequest([new CreateMediaOperation(null, Id(copyId), "image/jpeg", 100, new string('a', 64), null)]),
            ct);
        Guid mediaId = Assert.Single(mediaCreated.Results).RecordId;
        await BatchAssert.RejectedAsync(executor, actor, [new DeleteRecordOperation(null, "citation_holding", Id(copyId))], "record_in_use", ct);

        await saves.DeleteAsync(actor, citationId, false, ct);

        await using (KapwaDbContext read = database.CreateDbContext())
        {
            Assert.False(await read.Media.AnyAsync(m => m.Id == mediaId, ct));
            Assert.False(await read.CitationHoldings.AnyAsync(c => c.Id == copyId, ct));
            Assert.NotNull((await read.CitationHoldings.IgnoreQueryFilters().SingleAsync(c => c.Id == copyId, ct)).DeletedAt);
            Assert.Equal(AuditOperationType.Delete, (await read.AuditEntries.SingleAsync(a => a.RecordType == "citation_holding" && a.RecordId == copyId && a.OperationType == AuditOperationType.Delete, ct)).OperationType);
        }

        BatchResult removed = await executor.ExecuteAsync(
            actor,
            new BatchRequest([new DeleteRecordOperation(null, "holding", Id(holdingId))]),
            ct);
        Assert.Equal("holding", Assert.Single(removed.Results).RecordType);
    }

    [Fact]
    public async Task Media_on_a_holding_keeps_its_file_name_and_a_holding_takes_given_bytes_once()
    {
        TestDatabase database = await postgres.CreateMigratedDatabaseAsync();
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using ServiceProvider provider = TestServices.Build(database.ConnectionString);
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        BatchExecutor executor = scope.ServiceProvider.GetRequiredService<BatchExecutor>();
        string id = Guid.NewGuid().ToString("N");
        Actor actor = await TestActors.CreateAsync(scope.ServiceProvider, $"owner-{id}", ct);
        static RecordRef Id(Guid value) => new(value, null);

        BatchResult made = await executor.ExecuteAsync(
            actor,
            new BatchRequest(
                [
                    new CreateSourceOperation("s", $"Register {id}"),
                    new CreateRepositoryOperation("r1", $"Archive A {id}"),
                    new CreateRepositoryOperation("r2", $"Archive B {id}"),
                    new CreateHoldingOperation(null, new RecordRef(null, "s"), new RecordRef(null, "r1")),
                    new CreateHoldingOperation(null, new RecordRef(null, "s"), new RecordRef(null, "r2")),
                    new CreateCitationOperation("c", new RecordRef(null, "s"), "no. 1"),
                ]),
            ct);
        Guid first = made.Results[3].RecordId;
        Guid second = made.Results[4].RecordId;
        Guid citationId = made.Results[5].RecordId;
        string hash = new('b', 64);

        BatchResult stored = await executor.ExecuteAsync(
            actor,
            new BatchRequest([new CreateHoldingMediaOperation(null, Id(first), "application/pdf", 3_000_000_000, hash, "004012345_00123.pdf", "Baptisms 1890")]),
            ct);
        Guid mediaId = Assert.Single(stored.Results).RecordId;

        await using (KapwaDbContext read = database.CreateDbContext())
        {
            MediaItem media = await read.Media.SingleAsync(m => m.Id == mediaId, ct);
            Assert.Equal(first, media.HoldingId);
            Assert.Null(media.CitationHoldingId);
            Assert.Equal("004012345_00123.pdf", media.FileName);
            Assert.Equal("Baptisms 1890", media.Caption);
            Assert.Equal(3_000_000_000, media.ByteSize);

            AuditEntry audit = await read.AuditEntries.SingleAsync(a => a.BatchId == stored.BatchId, ct);
            Assert.Equal("media", audit.RecordType);
            Assert.Contains(first.ToString(), audit.After);
            Assert.Contains("004012345_00123.pdf", audit.After);
        }

        await BatchAssert.RejectedAsync(
            executor,
            actor,
            [new CreateHoldingMediaOperation(null, Id(first), "application/pdf", 3_000_000_000, hash, "other.pdf", null)],
            "media_exists",
            ct);
        await executor.ExecuteAsync(
            actor,
            new BatchRequest([new CreateHoldingMediaOperation(null, Id(second), "application/pdf", 3_000_000_000, hash, "other.pdf", null)]),
            ct);

        await BatchAssert.RejectedAsync(
            executor,
            actor,
            [new CreateHoldingMediaOperation(null, Id(Guid.NewGuid()), "application/pdf", 10, new string('c', 64), null, null)],
            "record_not_found",
            ct);
        await BatchAssert.RejectedAsync(
            executor,
            actor,
            [new CreateHoldingMediaOperation(null, Id(first), "application/pdf", 0, new string('c', 64), null, null)],
            "invalid_media",
            ct);

        BatchResult copy = await executor.ExecuteAsync(
            actor,
            new BatchRequest([new CreateCitationHoldingOperation(null, Id(citationId), Id(first), null, null)]),
            ct);
        BatchResult image = await executor.ExecuteAsync(
            actor,
            new BatchRequest([new CreateMediaOperation(null, Id(Assert.Single(copy.Results).RecordId), "image/jpeg", 100, new string('d', 64), null, "page.jpg")]),
            ct);
        await using (KapwaDbContext read = database.CreateDbContext())
        {
            Assert.Equal("page.jpg", (await read.Media.SingleAsync(m => m.Id == Assert.Single(image.Results).RecordId, ct)).FileName);
        }

        await BatchAssert.RejectedAsync(
            executor,
            actor,
            [new CreateHoldingMediaOperation(null, Id(first), "application/pdf", 10, new string('e', 64), new string('x', 513), null)],
            "invalid_text",
            ct);
    }

    [Fact]
    public async Task A_holding_with_a_live_file_cannot_be_deleted_alone()
    {
        TestDatabase database = await postgres.CreateMigratedDatabaseAsync();
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using ServiceProvider provider = TestServices.Build(database.ConnectionString);
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        BatchExecutor executor = scope.ServiceProvider.GetRequiredService<BatchExecutor>();
        string id = Guid.NewGuid().ToString("N");
        Actor actor = await TestActors.CreateAsync(scope.ServiceProvider, $"owner-{id}", ct);
        static RecordRef Id(Guid value) => new(value, null);

        BatchResult made = await executor.ExecuteAsync(
            actor,
            new BatchRequest(
                [
                    new CreateSourceOperation("s", $"Register {id}"),
                    new CreateRepositoryOperation("r", $"Archive {id}"),
                    new CreateHoldingOperation(null, new RecordRef(null, "s"), new RecordRef(null, "r")),
                ]),
            ct);
        Guid holdingId = made.Results[2].RecordId;
        BatchResult stored = await executor.ExecuteAsync(
            actor,
            new BatchRequest([new CreateHoldingMediaOperation(null, Id(holdingId), "application/pdf", 10, new string('f', 64), "register.pdf", null)]),
            ct);
        Guid mediaId = Assert.Single(stored.Results).RecordId;

        await BatchAssert.RejectedAsync(executor, actor, [new DeleteRecordOperation(null, "holding", Id(holdingId))], "record_in_use", ct);

        BatchResult removed = await executor.ExecuteAsync(
            actor,
            new BatchRequest([new DeleteRecordOperation(null, "media", Id(mediaId)), new DeleteRecordOperation(null, "holding", Id(holdingId))]),
            ct);
        Assert.Equal(2, removed.Results.Count);
    }

    [Fact]
    public async Task A_repository_is_deleted_only_once_no_source_lists_it()
    {
        TestDatabase database = await postgres.CreateMigratedDatabaseAsync();
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using ServiceProvider provider = TestServices.Build(database.ConnectionString);
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        BatchExecutor executor = scope.ServiceProvider.GetRequiredService<BatchExecutor>();
        string id = Guid.NewGuid().ToString("N");
        Actor actor = await TestActors.CreateAsync(scope.ServiceProvider, $"owner-{id}", ct);
        static RecordRef Id(Guid value) => new(value, null);

        BatchResult made = await executor.ExecuteAsync(
            actor,
            new BatchRequest(
                [
                    new CreateSourceOperation("s", $"Register {id}"),
                    new CreateRepositoryOperation("r", "Parish archive"),
                    new CreateHoldingOperation(null, new RecordRef(null, "s"), new RecordRef(null, "r")),
                ]),
            ct);
        Guid repositoryId = made.Results[1].RecordId;
        Guid holdingId = made.Results[2].RecordId;

        await BatchAssert.RejectedAsync(executor, actor, [new DeleteRecordOperation(null, "repository", Id(repositoryId))], "record_in_use", ct);

        BatchResult removed = await executor.ExecuteAsync(
            actor,
            new BatchRequest([new DeleteRecordOperation(null, "holding", Id(holdingId))]),
            ct);
        Assert.Equal("holding", Assert.Single(removed.Results).RecordType);

        BatchResult deleted = await executor.ExecuteAsync(
            actor,
            new BatchRequest([new DeleteRecordOperation(null, "repository", Id(repositoryId))]),
            ct);
        Assert.Equal("repository", Assert.Single(deleted.Results).RecordType);

        await using (KapwaDbContext read = database.CreateDbContext())
        {
            Assert.Equal(0, await read.Repositories.CountAsync(ct));
            Assert.Equal(0, await read.Holdings.CountAsync(ct));
            AuditEntry audit = await read.AuditEntries.SingleAsync(a => a.BatchId == deleted.BatchId, ct);
            Assert.Equal(AuditOperationType.Delete, audit.OperationType);
        }

        BatchResult again = await executor.ExecuteAsync(
            actor,
            new BatchRequest([new CreateRepositoryOperation(null, "Parish archive")]),
            ct);
        Assert.NotEqual(repositoryId, again.Results[0].RecordId);
    }

    [Fact]
    public async Task A_citation_and_a_source_each_store_a_date_with_its_sort_date_and_refuse_one_outside_the_grammar()
    {
        TestDatabase database = await postgres.CreateMigratedDatabaseAsync();
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using ServiceProvider provider = TestServices.Build(database.ConnectionString);
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        BatchExecutor executor = scope.ServiceProvider.GetRequiredService<BatchExecutor>();
        Actor actor = await TestActors.CreateAsync(scope.ServiceProvider, $"owner-{Guid.NewGuid():N}", ct);

        BatchResult created = await executor.ExecuteAsync(
            actor,
            new BatchRequest(
                [
                    new CreateSourceOperation("s", "Register", null, null, "bet 1915-12-01 and 1918-10-31"),
                    new CreateCitationOperation("c", new RecordRef(null, "s"), "no. 1", null, "1917-10-14"),
                ]),
            ct);
        Guid sourceId = created.Results[0].RecordId;
        Guid citationId = created.Results[1].RecordId;

        await using (KapwaDbContext read = database.CreateDbContext())
        {
            Source source = await read.Sources.SingleAsync(ct);
            Assert.Equal(
                ("bet 1915-12-01 and 1918-10-31", new DateOnly(1915, 12, 1), new DateOnly(1918, 10, 31), "between", Vocabulary.Gregorian),
                (source.Date, source.SortDate, source.SortDateEnd, source.DateQualifier, source.Calendar));
            Citation citation = await read.Citations.SingleAsync(ct);
            Assert.Equal(("1917-10-14", new DateOnly(1917, 10, 14)), (citation.Date, citation.SortDate));
            List<AuditEntry> audit = await read.AuditEntries.Where(a => a.BatchId == created.BatchId).ToListAsync(ct);
            Assert.Equal(2, audit.Count(a => a.After!.Contains("\"sortDate\"")));
        }

        await BatchAssert.RejectedAsync(
            executor,
            actor,
            [new CreateSourceOperation("s", "Other", null, null, "31 Feb 1900")],
            "invalid_date",
            ct);
        await BatchAssert.RejectedAsync(
            executor,
            actor,
            [new CreateSourceOperation("s", "Other"), new CreateCitationOperation("c", new RecordRef(null, "s"), "no. 1", null, "31 Feb 1900")],
            "invalid_date",
            ct);

        await executor.ExecuteAsync(
            actor,
            new BatchRequest(
                [
                    new UpdateSourceOperation(null, new RecordRef(sourceId, null), "Register"),
                    new UpdateCitationOperation(null, new RecordRef(citationId, null), "no. 1"),
                ]),
            ct);

        await using (KapwaDbContext read = database.CreateDbContext())
        {
            Source source = await read.Sources.SingleAsync(ct);
            Assert.Equal((null, null, null, null, null), (source.DateAsWritten, source.Date, source.SortDate, source.SortDateEnd, source.DateQualifier));
            Citation citation = await read.Citations.SingleAsync(ct);
            Assert.Equal((null, null, null, null), (citation.Date, citation.SortDate, citation.SortDateEnd, citation.DateQualifier));
        }
    }
}
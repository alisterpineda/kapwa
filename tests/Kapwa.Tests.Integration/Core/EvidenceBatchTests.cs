using Kapwa.Core;
using Kapwa.Core.Model;
using Kapwa.Core.Services;
using Kapwa.Core.Writes;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Kapwa.Tests.Integration.Core;

public class EvidenceBatchTests(PostgresFixture postgres)
{
    [Fact]
    public async Task Citation_names_are_written_updated_and_linked_as_versioned_audited_rows()
    {
        TestDatabase database = await postgres.CreateMigratedDatabaseAsync();
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using ServiceProvider provider = TestServices.Build(database.ConnectionString);
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        string id = Guid.NewGuid().ToString("N");
        Actor actor = await TestActors.CreateAsync(scope.ServiceProvider, $"owner-{id}", ct);

        Guid citationId = Guid.Empty;
        Guid personId = Guid.Empty;
        Guid unlinked = Guid.Empty;
        Guid linked = Guid.Empty;
        Guid firstBatchId = await TestWrites.RunAsync(
            scope.ServiceProvider,
            actor,
            async (writes, ct) =>
            {
                Guid sourceId = await writes.CreateSourceAsync($"Register {id}", null, null, ct);
                citationId = await writes.CreateCitationAsync(sourceId, new CitationValues("no. 1", null, null, null), ct);
                personId = await writes.CreatePersonAsync("male", null, ct);
                unlinked = await writes.CreateCitationNameAsync(citationId, 0, "Pedro", "the groom", null, null, ct);
                linked = await writes.CreateCitationNameAsync(citationId, 1, "Ana", null, null, personId, ct);
            },
            ct);

        Guid secondBatchId = await TestWrites.RunAsync(
            scope.ServiceProvider,
            actor,
            async (writes, ct) =>
            {
                await writes.UpdateCitationNameAsync(unlinked, "Pedro Cruz", "the groom, a widower", null, ct);
                await writes.LinkCitationNameAsync(unlinked, personId, ct);
            },
            ct);

        await using (KapwaDbContext read = database.CreateDbContext())
        {
            List<CitationName> names = await read.CitationNames.OrderBy(n => n.Position).ToListAsync(ct);
            Assert.Equal(
                [("Pedro Cruz", "the groom, a widower", personId, 3), ("Ana", null, personId, 1)],
                names.Select(n => (n.NameAsWritten, n.Notes, n.PersonId, n.Version)));
            Assert.Equal(citationId, names[0].CitationId);

            List<AuditEntry> created = await read.AuditEntries.Where(a => a.BatchId == firstBatchId && a.RecordType == "citation_name").ToListAsync(ct);
            Assert.Equal(2, created.Count);
            Assert.All(created, a => Assert.Equal(AuditOperationType.Create, a.OperationType));
            Assert.Equal(["citation_name", "citation_name"], created.Select(a => a.RecordType));

            List<AuditEntry> changed = await read.AuditEntries.Where(a => a.BatchId == secondBatchId).OrderBy(a => a.Sequence).ToListAsync(ct);
            Assert.Equal([AuditOperationType.Update, AuditOperationType.Link], changed.Select(a => a.OperationType));
            Assert.Equal([2, 3], changed.Select(a => a.VersionAfter));
            Assert.Contains("\"Pedro\"", changed[0].Before);
            Assert.Contains("Pedro Cruz", changed[0].After);
            Assert.Contains("\"personId\": null", changed[1].Before);
            Assert.Contains(personId.ToString(), changed[1].After);
        }

        Task Refuse(Func<TreeWrites, CancellationToken, Task> work, string code) =>
            WriteAssert.RejectedAsync(scope.ServiceProvider, actor, work, code, ct);

        await Refuse((writes, ct) => writes.LinkCitationNameAsync(unlinked, personId, ct), "already_linked");
        await Refuse((writes, ct) => writes.LinkCitationNameAsync(linked, personId, ct), "already_linked");
        await Refuse((writes, ct) => writes.CreateCitationNameAsync(citationId, -1, null, null, null, null, ct), "invalid_value");
        await Refuse((writes, ct) => writes.UpdateCitationNameAsync(linked, new string('x', 513), null, null, ct), "invalid_text");
    }

    [Fact]
    public async Task A_citation_name_keeps_search_text_that_follows_its_spelling()
    {
        TestDatabase database = await postgres.CreateMigratedDatabaseAsync();
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using ServiceProvider provider = TestServices.Build(database.ConnectionString);
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        string id = Guid.NewGuid().ToString("N");
        Actor actor = await TestActors.CreateAsync(scope.ServiceProvider, $"owner-{id}", ct);

        Guid written = Guid.Empty;
        Guid unwritten = Guid.Empty;
        await TestWrites.RunAsync(
            scope.ServiceProvider,
            actor,
            async (writes, ct) =>
            {
                Guid sourceId = await writes.CreateSourceAsync($"Register {id}", null, null, ct);
                Guid citationId = await writes.CreateCitationAsync(sourceId, new CitationValues("no. 1", null, null, null), ct);
                written = await writes.CreateCitationNameAsync(citationId, 0, "José  ALAGÓN", null, null, null, ct);
                unwritten = await writes.CreateCitationNameAsync(citationId, 1, null, "the godmother", null, null, ct);
            },
            ct);

        async Task<(string?, string)> ReadAsync(Guid citationName)
        {
            await using KapwaDbContext read = database.CreateDbContext();
            CitationName row = await read.CitationNames.SingleAsync(n => n.Id == citationName, ct);
            return (row.NameAsWritten, row.SearchText);
        }

        Assert.Equal(("José  ALAGÓN", "jose alagon"), await ReadAsync(written));
        Assert.Equal((null, ""), await ReadAsync(unwritten));

        await TestWrites.RunAsync(scope.ServiceProvider, actor, (writes, ct) => writes.UpdateCitationNameAsync(written, "Josefa", null, null, ct), ct);
        Assert.Equal(("Josefa", "josefa"), await ReadAsync(written));
    }

    [Fact]
    public async Task A_citation_name_is_stored_when_its_search_text_is_longer_than_the_name()
    {
        TestDatabase database = await postgres.CreateMigratedDatabaseAsync();
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using ServiceProvider provider = TestServices.Build(database.ConnectionString);
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        string id = Guid.NewGuid().ToString("N");
        Actor actor = await TestActors.CreateAsync(scope.ServiceProvider, $"owner-{id}", ct);

        // Normalising takes each Hangul syllable apart, so the search text of a name the limit allows runs past it.
        string name = new('한', 300);
        Guid nameId = Guid.Empty;
        await TestWrites.RunAsync(
            scope.ServiceProvider,
            actor,
            async (writes, ct) =>
            {
                Guid sourceId = await writes.CreateSourceAsync($"Register {id}", null, null, ct);
                Guid citationId = await writes.CreateCitationAsync(sourceId, new CitationValues("no. 1", null, null, null), ct);
                nameId = await writes.CreateCitationNameAsync(citationId, 0, name, null, null, null, ct);
            },
            ct);

        await using KapwaDbContext read = database.CreateDbContext();
        CitationName row = await read.CitationNames.SingleAsync(n => n.Id == nameId, ct);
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
        string id = Guid.NewGuid().ToString("N");
        Actor actor = await TestActors.CreateAsync(scope.ServiceProvider, $"owner-{id}", ct);

        Guid sourceId = Guid.Empty;
        Guid firstBatchId = await TestWrites.RunAsync(
            scope.ServiceProvider,
            actor,
            async (writes, ct) =>
            {
                sourceId = await writes.CreateSourceAsync($"Register {id}", null, null, ct);
                await writes.CreateCitationAsync(sourceId, new CitationValues("f. 84, no. 461", null, null, null), ct);
            },
            ct);

        await using (KapwaDbContext read = database.CreateDbContext())
        {
            Source source = await read.Sources.SingleAsync(ct);
            Citation citation = await read.Citations.SingleAsync(ct);
            Assert.Equal(1, source.Version);
            Assert.Equal(1, citation.Version);
            Assert.Equal(sourceId, citation.SourceId);

            List<AuditEntry> audit = await read.AuditEntries.Where(a => a.BatchId == firstBatchId).OrderBy(a => a.Sequence).ToListAsync(ct);
            Assert.Equal([0, 1], audit.Select(a => a.Sequence));
            Assert.Equal(["source", "citation"], audit.Select(a => a.RecordType));
            Assert.All(audit, a => Assert.Equal(1, a.VersionAfter));
            Assert.All(audit, a =>
            {
                Assert.Equal(AuditOperationType.Create, a.OperationType);
                Assert.Null(a.Before);
            });
            Assert.Contains($"Register {id}", audit[0].After);
            Assert.Contains("461", audit[1].After);
        }

        Task<Guid> Run(Func<TreeWrites, CancellationToken, Task> work) => TestWrites.RunAsync(scope.ServiceProvider, actor, work, ct);
        Task Refuse(Func<TreeWrites, CancellationToken, Task> work, string code) =>
            WriteAssert.RejectedAsync(scope.ServiceProvider, actor, work, code, ct);

        await Run((writes, ct) => writes.CreateCitationAsync(sourceId, new CitationValues("no. 461", null, null, null), ct));
        await Run((writes, ct) => writes.CreateCitationAsync(sourceId, new CitationValues("no. 462", null, null, null), ct));
        await Run((writes, ct) => writes.CreateCitationAsync(sourceId, new CitationValues("no. 464", null, null, null), ct));
        await Refuse((writes, ct) => writes.CreateCitationAsync(Guid.NewGuid(), new CitationValues("no. 465", null, null, null), ct), "record_not_found");

        await Refuse((writes, ct) => writes.CreateSourceAsync("Bad\0title", null, null, ct), "invalid_text");

        string queued = $"Q-{id}";
        await Refuse(
            async (writes, ct) =>
            {
                await writes.CreateSourceAsync(queued, null, null, ct);
                await writes.CreateCitationAsync(Guid.NewGuid(), new CitationValues("no. 467", null, null, null), ct);
            },
            "record_not_found");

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
        string id = Guid.NewGuid().ToString("N");
        Actor actor = await TestActors.CreateAsync(scope.ServiceProvider, $"owner-{id}", ct);


        Guid sourceId = Guid.Empty;
        Guid citationId = Guid.Empty;
        Guid secondCitationId = Guid.Empty;
        await TestWrites.RunAsync(
            scope.ServiceProvider,
            actor,
            async (writes, ct) =>
            {
                sourceId = await writes.CreateSourceAsync($"Register {id}", null, null, ct);
                citationId = await writes.CreateCitationAsync(sourceId, new CitationValues("f. 84, no. 1", null, null, null), ct);
                secondCitationId = await writes.CreateCitationAsync(sourceId, new CitationValues("no. 2", null, null, null), ct);
            },
            ct);

        string newTitle = $"Registro Nuevo Ñandú {id}";
        Guid updatedBatchId = await TestWrites.RunAsync(
            scope.ServiceProvider,
            actor,
            async (writes, ct) =>
            {
                await writes.UpdateSourceAsync(sourceId, newTitle, null, null, ct);
                await writes.UpdateCitationAsync(citationId, new CitationValues("f. 85, no. 1", null, null, null), ct);
            },
            ct);

        Guid[] updatedIds = [sourceId, citationId];

        await using (KapwaDbContext read = database.CreateDbContext())
        {
            Source source = await read.Sources.SingleAsync(ct);
            Assert.Equal((2, newTitle, TextNormalizer.Normalize(newTitle)), (source.Version, source.Title, source.SearchText));
            Assert.Equal((2, "f. 85, no. 1"), ((await read.Citations.SingleAsync(c => c.Id == citationId, ct)) is { } c ? (c.Version, c.Locator) : default));

            List<AuditEntry> audit = await read.AuditEntries.Where(a => a.BatchId == updatedBatchId).OrderBy(a => a.Sequence).ToListAsync(ct);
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
        await TestWrites.RunAsync(scope.ServiceProvider, actor, (writes, ct) => writes.UpdateCitationAsync(citationId, new CitationValues("f. 85, no. 1", null, null, null), ct), ct);
        await using (KapwaDbContext read = database.CreateDbContext())
        {
            Assert.Equal(3, (await read.Citations.SingleAsync(c => c.Id == citationId, ct)).Version);
        }

        await TestWrites.RunAsync(scope.ServiceProvider, actor, (writes, ct) => writes.UpdateCitationAsync(secondCitationId, new CitationValues("no. 1", null, null, null), ct), ct);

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
        string id = Guid.NewGuid().ToString("N");
        Actor actor = await TestActors.CreateAsync(scope.ServiceProvider, $"owner-{id}", ct);

        Guid sourceId = Guid.Empty;
        Guid firstRepository = Guid.Empty;
        Guid secondRepository = Guid.Empty;
        Guid holdingId = Guid.Empty;
        Guid firstBatchId = await TestWrites.RunAsync(
            scope.ServiceProvider,
            actor,
            async (writes, ct) =>
            {
                sourceId = await writes.CreateSourceAsync($"Register {id}", null, null, ct);
                firstRepository = await writes.CreateRepositoryAsync("FamilySearch", null, null, ct);
                secondRepository = await writes.CreateRepositoryAsync("Parish archive", null, null, ct);
                holdingId = await writes.CreateHoldingAsync(sourceId, firstRepository, "film 007768837", null, ct);
            },
            ct);

        await using (KapwaDbContext read = database.CreateDbContext())
        {
            Holding holding = await read.Holdings.SingleAsync(ct);
            Assert.Equal((holdingId, sourceId, firstRepository, "film 007768837", 1), (holding.Id, holding.SourceId, holding.RepositoryId, holding.Note, holding.Version));
            AuditEntry audit = await read.AuditEntries.SingleAsync(a => a.BatchId == firstBatchId && a.RecordType == "holding", ct);
            Assert.Equal(AuditOperationType.Create, audit.OperationType);
            Assert.Equal(holdingId, audit.RecordId);
            Assert.Contains("film 007768837", audit.After);
        }

        Guid updatedBatchId = await TestWrites.RunAsync(scope.ServiceProvider, actor, (writes, ct) => writes.UpdateHoldingAsync(holdingId, "digital copy", null, ct), ct);
        await using (KapwaDbContext read = database.CreateDbContext())
        {
            Holding updatedHolding = await read.Holdings.SingleAsync(ct);
            Assert.Equal(("digital copy", 2), (updatedHolding.Note, updatedHolding.Version));
            AuditEntry audit = await read.AuditEntries.SingleAsync(a => a.BatchId == updatedBatchId, ct);
            Assert.Equal(AuditOperationType.Update, audit.OperationType);
            Assert.Contains("film 007768837", audit.Before);
            Assert.Contains("digital copy", audit.After);
        }

        Task Refuse(Func<TreeWrites, CancellationToken, Task> work, string code) =>
            WriteAssert.RejectedAsync(scope.ServiceProvider, actor, work, code, ct);

        await Refuse((writes, ct) => writes.CreateHoldingAsync(sourceId, firstRepository, null, null, ct), "holding_exists");
        await Refuse((writes, ct) => writes.CreateHoldingAsync(sourceId, secondRepository, new string('x', TextLimits.Notes + 1), null, ct), "invalid_text");
        await Refuse((writes, ct) => writes.UpdateHoldingAsync(holdingId, "bad\0note", null, ct), "invalid_text");

        await TestWrites.RunAsync(scope.ServiceProvider, actor, (writes, ct) => writes.CreateHoldingAsync(sourceId, secondRepository, null, null, ct), ct);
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
        string id = Guid.NewGuid().ToString("N");
        Actor actor = await TestActors.CreateAsync(scope.ServiceProvider, $"owner-{id}", ct);

        Guid sourceId = Guid.Empty;
        Guid repositoryId = Guid.Empty;
        Guid holdingId = Guid.Empty;
        Guid createdBatchId = await TestWrites.RunAsync(
            scope.ServiceProvider,
            actor,
            async (writes, ct) =>
            {
                sourceId = await writes.CreateSourceAsync($"Register {id}", null, null, ct);
                repositoryId = await writes.CreateRepositoryAsync("FamilySearch", null, "https://archive.example/", ct);
                holdingId = await writes.CreateHoldingAsync(sourceId, repositoryId, "film 1", "https://example.org/catalog/1", ct);
            },
            ct);

        await using (KapwaDbContext read = database.CreateDbContext())
        {
            Assert.Equal("https://archive.example/", (await read.Repositories.SingleAsync(ct)).Url);
            Holding holding = await read.Holdings.SingleAsync(ct);
            Assert.Equal(("film 1", "https://example.org/catalog/1"), (holding.Note, holding.Url));
            AuditEntry repositoryAudit = await read.AuditEntries.SingleAsync(a => a.BatchId == createdBatchId && a.RecordType == "repository", ct);
            Assert.Contains("https://archive.example/", repositoryAudit.After);
            AuditEntry holdingAudit = await read.AuditEntries.SingleAsync(a => a.BatchId == createdBatchId && a.RecordType == "holding", ct);
            Assert.Contains("https://example.org/catalog/1", holdingAudit.After);
        }

        Guid changedBatchId = await TestWrites.RunAsync(
            scope.ServiceProvider, actor, (writes, ct) => writes.UpdateHoldingAsync(holdingId, "film 1", "https://example.org/catalog/2", ct), ct);
        await using (KapwaDbContext read = database.CreateDbContext())
        {
            Holding holding = await read.Holdings.SingleAsync(ct);
            Assert.Equal(("film 1", "https://example.org/catalog/2"), (holding.Note, holding.Url));
            AuditEntry audit = await read.AuditEntries.SingleAsync(a => a.BatchId == changedBatchId, ct);
            Assert.Contains("https://example.org/catalog/1", audit.Before);
            Assert.Contains("https://example.org/catalog/2", audit.After);
        }

        await TestWrites.RunAsync(
            scope.ServiceProvider,
            actor,
            async (writes, ct) =>
            {
                await writes.UpdateHoldingAsync(holdingId, "film 1", null, ct);
                await writes.UpdateRepositoryAsync(repositoryId, "FamilySearch", null, null, ct);
            },
            ct);
        await using (KapwaDbContext read = database.CreateDbContext())
        {
            Assert.Null((await read.Holdings.SingleAsync(ct)).Url);
            Assert.Null((await read.Repositories.SingleAsync(ct)).Url);
        }

        string tooLong = new('x', TextLimits.Short + 1);
        Task Refuse(Func<TreeWrites, CancellationToken, Task> work) =>
            WriteAssert.RejectedAsync(scope.ServiceProvider, actor, work, "invalid_text", ct);

        await Refuse((writes, ct) => writes.CreateRepositoryAsync("Parish archive", null, tooLong, ct));
        await Refuse((writes, ct) => writes.UpdateRepositoryAsync(repositoryId, "FamilySearch", null, tooLong, ct));
        await Refuse((writes, ct) => writes.CreateHoldingAsync(sourceId, repositoryId, null, tooLong, ct));
        await Refuse((writes, ct) => writes.UpdateHoldingAsync(holdingId, "film 1", tooLong, ct));
    }

    [Fact]
    public async Task A_repository_is_renamed_but_not_onto_the_name_of_another()
    {
        TestDatabase database = await postgres.CreateMigratedDatabaseAsync();
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using ServiceProvider provider = TestServices.Build(database.ConnectionString);
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        string id = Guid.NewGuid().ToString("N");
        Actor actor = await TestActors.CreateAsync(scope.ServiceProvider, $"owner-{id}", ct);

        Guid diocese = Guid.Empty;
        await TestWrites.RunAsync(
            scope.ServiceProvider,
            actor,
            async (writes, ct) =>
            {
                diocese = await writes.CreateRepositoryAsync("Diocesan archive", "Bohol", null, ct);
                await writes.CreateRepositoryAsync("FamilySearch", null, null, ct);
            },
            ct);

        await using (KapwaDbContext read = database.CreateDbContext())
        {
            Assert.Equal("Bohol", (await read.Repositories.SingleAsync(r => r.Id == diocese, ct)).Notes);
        }

        Guid renamedBatchId = await TestWrites.RunAsync(
            scope.ServiceProvider, actor, (writes, ct) => writes.UpdateRepositoryAsync(diocese, "Archdiocesan Archive", "Tagbilaran", null, ct), ct);
        await using (KapwaDbContext read = database.CreateDbContext())
        {
            Repository repository = await read.Repositories.SingleAsync(r => r.Id == diocese, ct);
            Assert.Equal(("Archdiocesan Archive", "Tagbilaran", "archdiocesan archive", 2), (repository.Name, repository.Notes, repository.SearchText, repository.Version));
            AuditEntry audit = await read.AuditEntries.SingleAsync(a => a.BatchId == renamedBatchId, ct);
            Assert.Contains("Diocesan archive", audit.Before);
            Assert.Contains("Archdiocesan Archive", audit.After);
        }

        await WriteAssert.RejectedAsync(scope.ServiceProvider, actor, (writes, ct) => writes.UpdateRepositoryAsync(diocese, "FamilySearch", null, null, ct), "repository_exists", ct);
        await WriteAssert.RejectedAsync(scope.ServiceProvider, actor, (writes, ct) => writes.UpdateRepositoryAsync(diocese, " ", null, null, ct), "invalid_text", ct);

        await TestWrites.RunAsync(
            scope.ServiceProvider, actor, (writes, ct) => writes.UpdateRepositoryAsync(diocese, "Archdiocesan Archive", null, null, ct), ct);
        await using (KapwaDbContext read = database.CreateDbContext())
        {
            Assert.Equal(3, (await read.Repositories.SingleAsync(r => r.Id == diocese, ct)).Version);
        }
    }

    [Fact]
    public async Task A_copy_is_written_on_a_holding_of_its_citation_s_source_and_audited()
    {
        TestDatabase database = await postgres.CreateMigratedDatabaseAsync();
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using ServiceProvider provider = TestServices.Build(database.ConnectionString);
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        CitationSaveService saves = scope.ServiceProvider.GetRequiredService<CitationSaveService>();
        string id = Guid.NewGuid().ToString("N");
        Actor actor = await TestActors.CreateAsync(scope.ServiceProvider, $"owner-{id}", ct);

        Guid citationId = Guid.Empty;
        Guid holdingId = Guid.Empty;
        Guid secondHoldingId = Guid.Empty;
        Guid foreignHoldingId = Guid.Empty;
        await TestWrites.RunAsync(
            scope.ServiceProvider,
            actor,
            async (writes, ct) =>
            {
                Guid sourceId = await writes.CreateSourceAsync($"Register {id}", null, null, ct);
                Guid otherSourceId = await writes.CreateSourceAsync($"Other register {id}", null, null, ct);
                Guid repositoryId = await writes.CreateRepositoryAsync($"Parish archive {id}", null, null, ct);
                Guid secondRepositoryId = await writes.CreateRepositoryAsync($"Diocesan archive {id}", null, null, ct);
                holdingId = await writes.CreateHoldingAsync(sourceId, repositoryId, null, null, ct);
                secondHoldingId = await writes.CreateHoldingAsync(sourceId, secondRepositoryId, null, null, ct);
                foreignHoldingId = await writes.CreateHoldingAsync(otherSourceId, repositoryId, null, null, ct);
                citationId = await writes.CreateCitationAsync(sourceId, new CitationValues("no. 1", null, null, null), ct);
            },
            ct);

        Guid copyId = Guid.Empty;
        Guid createdBatchId = await TestWrites.RunAsync(
            scope.ServiceProvider,
            actor,
            async (writes, ct) => copyId = await writes.CreateCitationHoldingAsync(citationId, holdingId, "f. 4v", "https://parish.example/1", ct),
            ct);

        Task Refuse(Func<TreeWrites, CancellationToken, Task> work, string code) =>
            WriteAssert.RejectedAsync(scope.ServiceProvider, actor, work, code, ct);

        await Refuse((writes, ct) => writes.CreateCitationHoldingAsync(citationId, foreignHoldingId, null, null, ct), "holding_not_of_source");
        await Refuse((writes, ct) => writes.CreateCitationHoldingAsync(citationId, holdingId, null, null, ct), "citation_holding_exists");
        await Refuse((writes, ct) => writes.CreateCitationHoldingAsync(citationId, secondHoldingId, new string('x', 513), null, ct), "invalid_text");
        await Refuse((writes, ct) => writes.UpdateCitationHoldingAsync(copyId, null, new string('x', 513), ct), "invalid_text");

        Guid updatedBatchId = await TestWrites.RunAsync(
            scope.ServiceProvider, actor, (writes, ct) => writes.UpdateCitationHoldingAsync(copyId, "f. 4v", "https://parish.example/2", ct), ct);

        await using (KapwaDbContext read = database.CreateDbContext())
        {
            CitationHolding copy = await read.CitationHoldings.SingleAsync(c => c.Id == copyId, ct);
            Assert.Equal(citationId, copy.CitationId);
            Assert.Equal(holdingId, copy.HoldingId);
            Assert.Equal("f. 4v", copy.Locator);
            Assert.Equal("https://parish.example/2", copy.Url);

            AuditEntry create = await read.AuditEntries.SingleAsync(a => a.BatchId == createdBatchId, ct);
            Assert.Equal(AuditOperationType.Create, create.OperationType);
            Assert.Equal("citation_holding", create.RecordType);
            Assert.Equal(1, create.VersionAfter);
            Assert.Contains("https://parish.example/1", create.After);

            AuditEntry update = await read.AuditEntries.SingleAsync(a => a.BatchId == updatedBatchId, ct);
            Assert.Equal(AuditOperationType.Update, update.OperationType);
            Assert.Equal(2, update.VersionAfter);
            Assert.Contains("https://parish.example/1", update.Before);
            Assert.Contains("https://parish.example/2", update.After);
            Assert.Contains("f. 4v", update.Before);
            Assert.Contains("f. 4v", update.After);
        }

        await Refuse((writes, ct) => writes.DeleteAsync("citation", citationId, ct), "record_in_use");
        await Refuse((writes, ct) => writes.DeleteAsync("holding", holdingId, ct), "record_in_use");

        Guid mediaId = Guid.Empty;
        await TestWrites.RunAsync(
            scope.ServiceProvider,
            actor,
            async (writes, ct) => mediaId = await writes.CreateCitationImageAsync(citationId, copyId, "image/jpeg", 100, new string('a', 64), null, null, ct),
            ct);
        Guid copyDeleteBatchId = await TestWrites.RunAsync(scope.ServiceProvider, actor, (writes, ct) => writes.DeleteAsync("citation_holding", copyId, ct), ct);
        await using (KapwaDbContext read = database.CreateDbContext())
        {
            CitationImage kept = await read.CitationImages.SingleAsync(m => m.Id == mediaId, ct);
            Assert.Equal(citationId, kept.CitationId);
            Assert.Null(kept.CitationHoldingId);
            Assert.False(await read.CitationHoldings.AnyAsync(c => c.Id == copyId, ct));
            Assert.Equal(
                [("citation_holding", AuditOperationType.Delete), ("citation_image", AuditOperationType.Update)],
                (await read.AuditEntries.Where(a => a.BatchId == copyDeleteBatchId).ToListAsync(ct)).Select(a => (a.RecordType, a.OperationType)).Order());
        }

        await saves.DeleteAsync(actor, citationId, false, ct);

        await using (KapwaDbContext read = database.CreateDbContext())
        {
            Assert.False(await read.CitationImages.AnyAsync(m => m.Id == mediaId, ct));
            Assert.False(await read.CitationHoldings.AnyAsync(c => c.Id == copyId, ct));
            Assert.NotNull((await read.CitationHoldings.IgnoreQueryFilters().SingleAsync(c => c.Id == copyId, ct)).DeletedAt);
            Assert.Equal(AuditOperationType.Delete, (await read.AuditEntries.SingleAsync(a => a.RecordType == "citation_holding" && a.RecordId == copyId && a.OperationType == AuditOperationType.Delete, ct)).OperationType);
        }

        Guid removedBatchId = await TestWrites.RunAsync(scope.ServiceProvider, actor, (writes, ct) => writes.DeleteAsync("holding", holdingId, ct), ct);
        await using (KapwaDbContext read = database.CreateDbContext())
        {
            AuditEntry removed = await read.AuditEntries.SingleAsync(a => a.BatchId == removedBatchId, ct);
            Assert.Equal(("holding", holdingId), (removed.RecordType, removed.RecordId));
        }
    }

    [Fact]
    public async Task Moving_a_citation_puts_it_and_its_copies_under_the_other_source()
    {
        TestDatabase database = await postgres.CreateMigratedDatabaseAsync();
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using ServiceProvider provider = TestServices.Build(database.ConnectionString);
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        string id = Guid.NewGuid().ToString("N");
        Actor actor = await TestActors.CreateAsync(scope.ServiceProvider, $"owner-{id}", ct);

        Guid sourceId = Guid.Empty;
        Guid otherSourceId = Guid.Empty;
        Guid secondRepositoryId = Guid.Empty;
        Guid firstHoldingId = Guid.Empty;
        Guid secondHoldingId = Guid.Empty;
        Guid otherFirstHoldingId = Guid.Empty;
        Guid citationId = Guid.Empty;
        Guid firstCopyId = Guid.Empty;
        Guid secondCopyId = Guid.Empty;
        await TestWrites.RunAsync(
            scope.ServiceProvider,
            actor,
            async (writes, ct) =>
            {
                sourceId = await writes.CreateSourceAsync($"Register {id}", null, null, ct);
                otherSourceId = await writes.CreateSourceAsync($"Other register {id}", null, null, ct);
                Guid firstRepositoryId = await writes.CreateRepositoryAsync($"Parish archive {id}", null, null, ct);
                secondRepositoryId = await writes.CreateRepositoryAsync($"Diocesan archive {id}", null, null, ct);
                firstHoldingId = await writes.CreateHoldingAsync(sourceId, firstRepositoryId, null, null, ct);
                secondHoldingId = await writes.CreateHoldingAsync(sourceId, secondRepositoryId, null, null, ct);
                otherFirstHoldingId = await writes.CreateHoldingAsync(otherSourceId, firstRepositoryId, "Film 1234", null, ct);
                citationId = await writes.CreateCitationAsync(sourceId, new CitationValues("no. 1", null, null, null), ct);
                firstCopyId = await writes.CreateCitationHoldingAsync(citationId, firstHoldingId, "f. 4v", "https://parish.example/1", ct);
                secondCopyId = await writes.CreateCitationHoldingAsync(citationId, secondHoldingId, "f. 9", "https://diocese.example/1", ct);
            },
            ct);

        Guid moveBatchId = await TestWrites.RunAsync(
            scope.ServiceProvider, actor, (writes, ct) => writes.MoveCitationAsync(citationId, otherSourceId, ct), ct);

        await using (KapwaDbContext read = database.CreateDbContext())
        {
            Assert.Equal(otherSourceId, (await read.Citations.SingleAsync(c => c.Id == citationId, ct)).SourceId);

            CitationHolding first = await read.CitationHoldings.SingleAsync(c => c.Id == firstCopyId, ct);
            Assert.Equal(otherFirstHoldingId, first.HoldingId);
            Assert.Equal(("f. 4v", "https://parish.example/1"), (first.Locator, first.Url));

            CitationHolding second = await read.CitationHoldings.SingleAsync(c => c.Id == secondCopyId, ct);
            Assert.NotEqual(secondHoldingId, second.HoldingId);
            Assert.Equal(("f. 9", "https://diocese.example/1"), (second.Locator, second.Url));
            Holding created = await read.Holdings.SingleAsync(h => h.Id == second.HoldingId, ct);
            Assert.Equal((otherSourceId, secondRepositoryId, null, null), (created.SourceId, created.RepositoryId, created.Note, created.Url));

            Assert.Equal(
                new[] { firstHoldingId, secondHoldingId }.Order(),
                (await read.Holdings.Where(h => h.SourceId == sourceId).Select(h => h.Id).ToListAsync(ct)).Order());
            Assert.Equal("Film 1234", (await read.Holdings.SingleAsync(h => h.Id == otherFirstHoldingId, ct)).Note);

            List<AuditEntry> updates = await read.AuditEntries
                .Where(a => a.BatchId == moveBatchId && a.OperationType == AuditOperationType.Update).ToListAsync(ct);
            Assert.Contains(updates, a => a.RecordType == "citation" && a.RecordId == citationId);
            Assert.Contains(updates, a => a.RecordType == "citation_holding" && a.RecordId == firstCopyId);
            Assert.Contains(updates, a => a.RecordType == "citation_holding" && a.RecordId == secondCopyId);
        }

        await WriteAssert.RejectedAsync(
            scope.ServiceProvider, actor, (writes, ct) => writes.MoveCitationAsync(citationId, Guid.NewGuid(), ct), "record_not_found", ct);

        int auditCount;
        await using (KapwaDbContext read = database.CreateDbContext())
        {
            auditCount = await read.AuditEntries.CountAsync(ct);
        }

        TreeWrites treeWrites = scope.ServiceProvider.GetRequiredService<TreeWrites>();
        Guid? unchangedBatchId = await scope.ServiceProvider.GetRequiredService<TreeWriter>()
            .RunAsync(actor, token => treeWrites.MoveCitationAsync(citationId, otherSourceId, token), ct);
        Assert.Null(unchangedBatchId);
        await using (KapwaDbContext read = database.CreateDbContext())
        {
            Assert.Equal(auditCount, await read.AuditEntries.CountAsync(ct));
        }
    }

    [Fact]
    public async Task Media_on_a_holding_keeps_its_file_name_and_a_holding_takes_given_bytes_once()
    {
        TestDatabase database = await postgres.CreateMigratedDatabaseAsync();
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using ServiceProvider provider = TestServices.Build(database.ConnectionString);
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        string id = Guid.NewGuid().ToString("N");
        Actor actor = await TestActors.CreateAsync(scope.ServiceProvider, $"owner-{id}", ct);

        Guid first = Guid.Empty;
        Guid second = Guid.Empty;
        Guid sourceId = Guid.Empty;
        Guid otherSource = Guid.Empty;
        Guid citationId = Guid.Empty;
        await TestWrites.RunAsync(
            scope.ServiceProvider,
            actor,
            async (writes, ct) =>
            {
                sourceId = await writes.CreateSourceAsync($"Register {id}", null, null, ct);
                Guid firstRepository = await writes.CreateRepositoryAsync($"Archive A {id}", null, null, ct);
                Guid secondRepository = await writes.CreateRepositoryAsync($"Archive B {id}", null, null, ct);
                first = await writes.CreateHoldingAsync(sourceId, firstRepository, null, null, ct);
                otherSource = await writes.CreateSourceAsync($"Ledger {id}", null, null, ct);
                second = await writes.CreateHoldingAsync(otherSource, secondRepository, null, null, ct);
                citationId = await writes.CreateCitationAsync(sourceId, new CitationValues("no. 1", null, null, null), ct);
            },
            ct);
        string hash = new('b', 64);

        Guid mediaId = Guid.Empty;
        Guid storedBatchId = await TestWrites.RunAsync(
            scope.ServiceProvider,
            actor,
            async (writes, ct) => mediaId = await writes.CreateSourceFileAsync(sourceId, first, "application/pdf", 3_000_000_000, hash, "Baptisms 1890", "004012345_00123.pdf", ct),
            ct);

        await using (KapwaDbContext read = database.CreateDbContext())
        {
            MediaItem media = await read.Media.SingleAsync(m => m.Id == mediaId, ct);
            Assert.Equal(sourceId, media.SourceId);
            Assert.Equal([first], await read.SourceFileHoldings.Where(l => l.MediaId == mediaId).Select(l => l.HoldingId).ToArrayAsync(ct));
            Assert.Equal("004012345_00123.pdf", media.OriginalFileName);
            Assert.Equal("Baptisms 1890", media.Name);
            Assert.Equal(3_000_000_000, media.ByteSize);

            AuditEntry audit = await read.AuditEntries.SingleAsync(a => a.BatchId == storedBatchId && a.RecordType == "media", ct);
            Assert.Equal("media", audit.RecordType);
            Assert.Contains(sourceId.ToString(), audit.After);
            Assert.Equal(1, await read.AuditEntries.CountAsync(a => a.BatchId == storedBatchId && a.RecordType == "source_file_holding", ct));
            Assert.Contains("004012345_00123.pdf", audit.After);
        }

        Task Refuse(Func<TreeWrites, CancellationToken, Task> work, string code) =>
            WriteAssert.RejectedAsync(scope.ServiceProvider, actor, work, code, ct);

        await Refuse((writes, ct) => writes.CreateSourceFileAsync(sourceId, first, "application/pdf", 3_000_000_000, hash, null, "other.pdf", ct), "media_exists");
        await TestWrites.RunAsync(scope.ServiceProvider, actor, (writes, ct) => writes.CreateSourceFileAsync(otherSource, second, "application/pdf", 3_000_000_000, hash, null, "other.pdf", ct), ct);

        await Refuse((writes, ct) => writes.CreateSourceFileAsync(Guid.NewGuid(), null, "application/pdf", 10, new string('c', 64), null, null, ct), "record_not_found");
        await Refuse((writes, ct) => writes.CreateSourceFileAsync(sourceId, first, "application/pdf", 0, new string('c', 64), null, null, ct), "invalid_media");

        Guid copyId = Guid.Empty;
        Guid imageId = Guid.Empty;
        await TestWrites.RunAsync(
            scope.ServiceProvider,
            actor,
            async (writes, ct) =>
            {
                copyId = await writes.CreateCitationHoldingAsync(citationId, first, null, null, ct);
                imageId = await writes.CreateCitationImageAsync(citationId, copyId, "image/jpeg", 100, new string('d', 64), null, "page.jpg", ct);
            },
            ct);
        await using (KapwaDbContext read = database.CreateDbContext())
        {
            Assert.Equal("page.jpg", (await read.CitationImages.SingleAsync(m => m.Id == imageId, ct)).OriginalFileName);
        }

        await Refuse((writes, ct) => writes.CreateSourceFileAsync(sourceId, first, "application/pdf", 10, new string('e', 64), null, new string('x', 513), ct), "invalid_text");
    }

    [Fact]
    public async Task A_holding_with_a_live_file_cannot_be_deleted_alone()
    {
        TestDatabase database = await postgres.CreateMigratedDatabaseAsync();
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using ServiceProvider provider = TestServices.Build(database.ConnectionString);
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        string id = Guid.NewGuid().ToString("N");
        Actor actor = await TestActors.CreateAsync(scope.ServiceProvider, $"owner-{id}", ct);

        Guid holdingId = Guid.Empty;
        Guid fileSource = Guid.Empty;
        await TestWrites.RunAsync(
            scope.ServiceProvider,
            actor,
            async (writes, ct) =>
            {
                fileSource = await writes.CreateSourceAsync($"Register {id}", null, null, ct);
                Guid repositoryId = await writes.CreateRepositoryAsync($"Archive {id}", null, null, ct);
                holdingId = await writes.CreateHoldingAsync(fileSource, repositoryId, null, null, ct);
            },
            ct);
        Guid mediaId = Guid.Empty;
        await TestWrites.RunAsync(
            scope.ServiceProvider,
            actor,
            async (writes, ct) => mediaId = await writes.CreateSourceFileAsync(fileSource, holdingId, "application/pdf", 10, new string('f', 64), null, "register.pdf", ct),
            ct);

        await WriteAssert.RejectedAsync(scope.ServiceProvider, actor, (writes, ct) => writes.DeleteAsync("holding", holdingId, ct), "record_in_use", ct);

        Guid removedBatchId = await TestWrites.RunAsync(
            scope.ServiceProvider,
            actor,
            async (writes, ct) =>
            {
                await writes.DeleteAsync("media", mediaId, ct);
                await writes.DeleteAsync("holding", holdingId, ct);
            },
            ct);
        await using KapwaDbContext read = database.CreateDbContext();
        Assert.Equal(3, await read.AuditEntries.CountAsync(a => a.BatchId == removedBatchId, ct));
    }

    [Fact]
    public async Task A_repository_is_deleted_only_once_no_source_lists_it()
    {
        TestDatabase database = await postgres.CreateMigratedDatabaseAsync();
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using ServiceProvider provider = TestServices.Build(database.ConnectionString);
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        string id = Guid.NewGuid().ToString("N");
        Actor actor = await TestActors.CreateAsync(scope.ServiceProvider, $"owner-{id}", ct);

        Guid repositoryId = Guid.Empty;
        Guid holdingId = Guid.Empty;
        await TestWrites.RunAsync(
            scope.ServiceProvider,
            actor,
            async (writes, ct) =>
            {
                Guid sourceId = await writes.CreateSourceAsync($"Register {id}", null, null, ct);
                repositoryId = await writes.CreateRepositoryAsync("Parish archive", null, null, ct);
                holdingId = await writes.CreateHoldingAsync(sourceId, repositoryId, null, null, ct);
            },
            ct);

        await WriteAssert.RejectedAsync(scope.ServiceProvider, actor, (writes, ct) => writes.DeleteAsync("repository", repositoryId, ct), "record_in_use", ct);

        Guid removedBatchId = await TestWrites.RunAsync(scope.ServiceProvider, actor, (writes, ct) => writes.DeleteAsync("holding", holdingId, ct), ct);
        Guid deletedBatchId = await TestWrites.RunAsync(scope.ServiceProvider, actor, (writes, ct) => writes.DeleteAsync("repository", repositoryId, ct), ct);

        await using (KapwaDbContext read = database.CreateDbContext())
        {
            Assert.Equal(0, await read.Repositories.CountAsync(ct));
            Assert.Equal(0, await read.Holdings.CountAsync(ct));
            AuditEntry audit = await read.AuditEntries.SingleAsync(a => a.BatchId == deletedBatchId, ct);
            Assert.Equal(AuditOperationType.Delete, audit.OperationType);
            Assert.Equal(("repository", repositoryId), (audit.RecordType, audit.RecordId));
            AuditEntry removed = await read.AuditEntries.SingleAsync(a => a.BatchId == removedBatchId, ct);
            Assert.Equal(("holding", holdingId), (removed.RecordType, removed.RecordId));
        }

        Guid again = Guid.Empty;
        await TestWrites.RunAsync(scope.ServiceProvider, actor, async (writes, ct) => again = await writes.CreateRepositoryAsync("Parish archive", null, null, ct), ct);
        Assert.NotEqual(repositoryId, again);
    }

    [Fact]
    public async Task A_citation_and_a_source_each_store_a_date_with_its_sort_date_and_refuse_one_outside_the_grammar()
    {
        TestDatabase database = await postgres.CreateMigratedDatabaseAsync();
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using ServiceProvider provider = TestServices.Build(database.ConnectionString);
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        Actor actor = await TestActors.CreateAsync(scope.ServiceProvider, $"owner-{Guid.NewGuid():N}", ct);

        Guid sourceId = Guid.Empty;
        Guid citationId = Guid.Empty;
        Guid createdBatchId = await TestWrites.RunAsync(
            scope.ServiceProvider,
            actor,
            async (writes, ct) =>
            {
                sourceId = await writes.CreateSourceAsync("Register", null, "bet 1915-12-01 and 1918-10-31", ct);
                citationId = await writes.CreateCitationAsync(sourceId, new CitationValues("no. 1", null, "1917-10-14", null), ct);
            },
            ct);

        await using (KapwaDbContext read = database.CreateDbContext())
        {
            Source source = await read.Sources.SingleAsync(ct);
            Assert.Equal(
                ("bet 1915-12-01 and 1918-10-31", new DateOnly(1915, 12, 1), new DateOnly(1918, 10, 31), "between", Vocabulary.Gregorian),
                (source.Date, source.SortDate, source.SortDateEnd, source.DateQualifier, source.Calendar));
            Citation citation = await read.Citations.SingleAsync(ct);
            Assert.Equal(("1917-10-14", new DateOnly(1917, 10, 14)), (citation.Date, citation.SortDate));
            List<AuditEntry> audit = await read.AuditEntries.Where(a => a.BatchId == createdBatchId).ToListAsync(ct);
            Assert.Equal(2, audit.Count(a => a.After!.Contains("\"sortDate\"")));
        }

        await WriteAssert.RejectedAsync(
            scope.ServiceProvider,
            actor,
            (writes, ct) => writes.CreateSourceAsync("Other", null, "31 Feb 1900", ct),
            "invalid_date",
            ct);
        await WriteAssert.RejectedAsync(
            scope.ServiceProvider,
            actor,
            async (writes, ct) =>
            {
                Guid otherSourceId = await writes.CreateSourceAsync("Other", null, null, ct);
                await writes.CreateCitationAsync(otherSourceId, new CitationValues("no. 1", null, "31 Feb 1900", null), ct);
            },
            "invalid_date",
            ct);

        await TestWrites.RunAsync(
            scope.ServiceProvider,
            actor,
            async (writes, ct) =>
            {
                await writes.UpdateSourceAsync(sourceId, "Register", null, null, ct);
                await writes.UpdateCitationAsync(citationId, new CitationValues("no. 1", null, null, null), ct);
            },
            ct);

        await using (KapwaDbContext read = database.CreateDbContext())
        {
            Source source = await read.Sources.SingleAsync(ct);
            Assert.Equal((null, null, null, null), (source.Date, source.SortDate, source.SortDateEnd, source.DateQualifier));
            Citation citation = await read.Citations.SingleAsync(ct);
            Assert.Equal((null, null, null, null), (citation.Date, citation.SortDate, citation.SortDateEnd, citation.DateQualifier));
        }
    }
}
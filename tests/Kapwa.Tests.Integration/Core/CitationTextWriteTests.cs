using Kapwa.Core;
using Kapwa.Core.Model;
using Kapwa.Core.Writes;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Kapwa.Tests.Integration.Core;

public class CitationTextWriteTests(PostgresFixture postgres)
{
    [Fact]
    public async Task A_transcription_is_stored_as_given_and_its_revision_rises_only_when_it_changes()
    {
        TestDatabase database = await postgres.CreateMigratedDatabaseAsync();
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using ServiceProvider provider = TestServices.Build(database.ConnectionString);
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        Actor actor = await TestActors.CreateAsync(scope.ServiceProvider, $"owner-{Guid.NewGuid():N}", ct);
        const string given = "Die 3 Maii\r\n  baptizavi Joséphum ";

        Guid citationId = Guid.Empty;
        await TestWrites.RunAsync(
            scope.ServiceProvider,
            actor,
            async (writes, ct) =>
            {
                Guid sourceId = await writes.CreateSourceAsync("Register", null, null, ct);
                citationId = await writes.CreateCitationAsync(sourceId, new CitationValues("no. 1", null, null, given), ct);
            },
            ct);

        await AssertStoredAsync(database, citationId, given, "die 3 maii baptizavi josephum", 0, ct);

        await TestWrites.RunAsync(
            scope.ServiceProvider, actor, (writes, ct) => writes.UpdateCitationAsync(citationId, new CitationValues("no. 1", "a note", null, given), ct), ct);
        await AssertStoredAsync(database, citationId, given, "die 3 maii baptizavi josephum", 0, ct);

        await TestWrites.RunAsync(
            scope.ServiceProvider, actor, (writes, ct) => writes.UpdateCitationAsync(citationId, new CitationValues("no. 1", "a note", null, "Another"), ct), ct);
        await AssertStoredAsync(database, citationId, "Another", "another", 1, ct);

        await TestWrites.RunAsync(
            scope.ServiceProvider, actor, (writes, ct) => writes.UpdateCitationAsync(citationId, new CitationValues("no. 1", "a note", null, null), ct), ct);
        await AssertStoredAsync(database, citationId, null, "", 2, ct);

        foreach (string refused in new[] { new string('a', TextLimits.Notes + 1), "a\0b", " \n " })
        {
            await WriteAssert.RejectedAsync(
                scope.ServiceProvider,
                actor,
                (writes, ct) => writes.UpdateCitationAsync(citationId, new CitationValues("no. 1", "a note", null, refused), ct),
                "invalid_text",
                ct);
        }
    }

    [Fact]
    public async Task A_translation_is_saved_once_per_language_against_the_transcription_as_it_stands()
    {
        TestDatabase database = await postgres.CreateMigratedDatabaseAsync();
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using ServiceProvider provider = TestServices.Build(database.ConnectionString);
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        IServiceProvider services = scope.ServiceProvider;
        Actor actor = await TestActors.CreateAsync(services, $"owner-{Guid.NewGuid():N}", ct);

        Guid citationId = Guid.Empty;
        Guid bareId = Guid.Empty;
        Guid translationId = Guid.Empty;
        await TestWrites.RunAsync(
            services,
            actor,
            async (writes, ct) =>
            {
                Guid sourceId = await writes.CreateSourceAsync("Register", null, null, ct);
                citationId = await writes.CreateCitationAsync(sourceId, new CitationValues("no. 1", null, null, "Baptizavi"), ct);
                bareId = await writes.CreateCitationAsync(sourceId, new CitationValues("no. 2", null, null, null), ct);
                await writes.SetCitationTranslationAsync(citationId, "ES", "Uno", ct);
                translationId = await writes.SetCitationTranslationAsync(citationId, "es", "Dos", ct);
            },
            ct);

        await using (KapwaDbContext read = database.CreateDbContext())
        {
            CitationTranslation row = await read.CitationTranslations.SingleAsync(ct);
            Assert.Equal(translationId, row.Id);
            Assert.Equal(("es", "Dos", "dos", 2, 0), (row.Language, row.Text, row.SearchText, row.Version, row.TranscriptionRevision));
            Assert.All(
                await read.AuditEntries.Where(a => a.RecordId == row.Id).ToListAsync(ct),
                a => Assert.Equal("citation_translation", a.RecordType));
            Assert.Equal(2, await read.AuditEntries.CountAsync(a => a.RecordId == row.Id, ct));
        }

        // Saving the same text against the same transcription writes nothing.
        int auditRows;
        await using (KapwaDbContext read = database.CreateDbContext())
        {
            auditRows = await read.AuditEntries.CountAsync(ct);
        }

        (Guid? batchId, Guid sameId) = await services.GetRequiredService<TreeWriter>().RunAsync(
            actor,
            ct => services.GetRequiredService<TreeWrites>().SetCitationTranslationAsync(citationId, "es", "Dos", ct),
            ct);
        Assert.Null(batchId);
        Assert.Equal(translationId, sameId);
        await using (KapwaDbContext read = database.CreateDbContext())
        {
            Assert.Equal(auditRows, await read.AuditEntries.CountAsync(ct));
        }

        // After the transcription changes, the same text is written again against the new revision.
        await TestWrites.RunAsync(
            services,
            actor,
            async (writes, ct) =>
            {
                await writes.UpdateCitationAsync(citationId, new CitationValues("no. 1", null, null, "Baptizavi eum"), ct);
                await writes.SetCitationTranslationAsync(citationId, "es", "Dos", ct);
            },
            ct);
        await using (KapwaDbContext read = database.CreateDbContext())
        {
            CitationTranslation row = await read.CitationTranslations.SingleAsync(ct);
            Assert.Equal((3, 1), (row.Version, row.TranscriptionRevision));
        }

        await WriteAssert.RejectedAsync(
            services, actor, (writes, ct) => writes.SetCitationTranslationAsync(citationId, "pt-BR", "Texto", ct), "invalid_language", ct);
        await WriteAssert.RejectedAsync(
            services, actor, (writes, ct) => writes.SetCitationTranslationAsync(citationId, "en", "  ", ct), "invalid_text", ct);
        await WriteAssert.RejectedAsync(
            services, actor, (writes, ct) => writes.SetCitationTranslationAsync(bareId, "en", "Text", ct), "translation_needs_transcription", ct);

        await WriteAssert.RejectedAsync(
            services,
            actor,
            (writes, ct) => writes.UpdateCitationAsync(citationId, new CitationValues("no. 1", null, null, null), ct),
            "translation_needs_transcription",
            ct);

        await TestWrites.RunAsync(
            services,
            actor,
            async (writes, ct) =>
            {
                await writes.DeleteAsync("citation_translation", translationId, ct);
                await writes.UpdateCitationAsync(citationId, new CitationValues("no. 1", null, null, null), ct);
            },
            ct);
        await AssertStoredAsync(database, citationId, null, "", 2, ct);
    }

    private static async Task AssertStoredAsync(TestDatabase database, Guid citationId, string? transcription, string searchText, int revision, CancellationToken ct)
    {
        await using KapwaDbContext read = database.CreateDbContext();
        Citation citation = await read.Citations.SingleAsync(c => c.Id == citationId, ct);
        Assert.Equal((transcription, searchText, revision), (citation.Transcription, citation.TranscriptionSearchText, citation.TranscriptionRevision));
    }
}

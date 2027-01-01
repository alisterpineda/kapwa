using Kapwa.Core;
using Kapwa.Core.Model;
using Kapwa.Core.Services;
using Kapwa.Core.Writes;

using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Kapwa.Tests.Integration.Host;

public class SearchTextRefreshTests(PostgresFixture postgres)
{
    [Fact]
    public async Task Search_text_a_migration_filled_in_sql_is_made_again_as_kapwa_writes_it()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User editor) = await TestTokens.MintAsync(factory, role: UserRole.Editor);
        TestDb testDb = new(connectionString);

        await using (AsyncServiceScope scope = factory.Services.CreateAsyncScope())
        {
            await new TestCreates(scope.ServiceProvider).PersonAsync(
                new Actor(editor.Id, editor.UserName!, "test"),
                new NewPerson("Ravi शर्मा", "male", [new NewNamePart("given", "Ravi"), new NewNamePart("paternal_surname", "शर्मा")]),
                ct);
        }

        // The surname as the name part migration's SQL fills it: the Devanagari virama is kept, where Kapwa drops it.
        await testDb.ExecuteAsync(
            """
            UPDATE "NameParts" SET "SearchText" =
                btrim(regexp_replace(lower(regexp_replace(normalize("Value", NFD), '[̀-ͯ]', '', 'g')), '\s+', ' ', 'g'));
            """,
            ct);
        string sharma = TextNormalizer.Normalize("शर्मा");
        Assert.Equal(0, await testDb.CountAsync("""SELECT count(*) FROM "NameParts" WHERE "SearchText" = @text""", ct, ("text", sharma)));
        long audited = await testDb.CountAsync("""SELECT count(*) FROM "AuditEntries" """, ct);

        await using (AsyncServiceScope scope = factory.Services.CreateAsyncScope())
        {
            KapwaDbContext db = scope.ServiceProvider.GetRequiredService<KapwaDbContext>();
            await AssertCorrectsAsync(1, db, ct);
        }

        // Corrected without an audit row or a new version: search text is derived, not something anyone wrote.
        Assert.Equal(1, await testDb.CountAsync("""SELECT count(*) FROM "NameParts" WHERE "SearchText" = @text AND "Version" = 1""", ct, ("text", sharma)));
        Assert.Equal(audited, await testDb.CountAsync("""SELECT count(*) FROM "AuditEntries" """, ct));
    }

    [Fact]
    public async Task A_transcriptions_search_text_is_made_again_from_its_text()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User editor) = await TestTokens.MintAsync(factory, role: UserRole.Editor);
        TestDb testDb = new(connectionString);

        await using (AsyncServiceScope scope = factory.Services.CreateAsyncScope())
        {
            await TestWrites.RunAsync(
                scope.ServiceProvider,
                new Actor(editor.Id, editor.UserName!, "test"),
                async (writes, token) =>
                {
                    Guid source = await writes.CreateSourceAsync(new("Register"), token);
                    Guid citation = await writes.CreateCitationAsync(source, new CitationValues("no. 1", null, null, "Joséphum\nfilium"), token);
                    await writes.SetCitationTranslationAsync(citation, "en", "Son of the Fisherman", token);
                },
                ct);
        }

        await testDb.ExecuteAsync("""UPDATE "Citations" SET "TranscriptionSearchText" = 'wrong' WHERE "Transcription" IS NOT NULL""", ct);
        await testDb.ExecuteAsync("""UPDATE "CitationTranslations" SET "SearchText" = 'wrong'""", ct);

        await using (AsyncServiceScope scope = factory.Services.CreateAsyncScope())
        {
            KapwaDbContext db = scope.ServiceProvider.GetRequiredService<KapwaDbContext>();
            await AssertCorrectsAsync(2, db, ct);
        }

        Assert.Equal(1, await testDb.CountAsync("""SELECT count(*) FROM "Citations" WHERE "TranscriptionSearchText" = @text""", ct, ("text", TextNormalizer.Normalize("Joséphum\nfilium"))));
        Assert.Equal(1, await testDb.CountAsync("""SELECT count(*) FROM "CitationTranslations" WHERE "SearchText" = @text""", ct, ("text", TextNormalizer.Normalize("Son of the Fisherman"))));
    }

    [Fact]
    public async Task A_citation_names_notes_search_text_is_made_again_from_its_notes()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        TestDatabase database = await postgres.CreateMigratedDatabaseAsync();
        TestDb testDb = new(database.ConnectionString);

        // With no search text for the notes, as the migration leaves the rows that were there before the column.
        await using (KapwaDbContext db = database.CreateDbContext())
        {
            Source source = new() { Title = "Register", SearchText = "register", CreatedAt = DateTimeOffset.UtcNow };
            Citation citation = new() { SourceId = source.Id, CreatedAt = DateTimeOffset.UtcNow };
            db.AddRange(
                source,
                citation,
                new CitationName { CitationId = citation.Id, Notes = "Padrino, tejedor de Ávila", CreatedAt = DateTimeOffset.UtcNow },
                new CitationName { CitationId = citation.Id, Position = 1, CreatedAt = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync(ct);
        }

        await using (KapwaDbContext db = database.CreateDbContext())
        {
            await AssertCorrectsAsync(1, db, ct);
        }

        Assert.Equal(1, await testDb.CountAsync("""SELECT count(*) FROM "CitationNames" WHERE "NotesSearchText" = @text""", ct, ("text", "padrino, tejedor de avila")));
    }

    [Fact]
    public async Task A_memos_search_text_is_made_again_from_its_title_and_text()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        TestDatabase database = await postgres.CreateMigratedDatabaseAsync();
        TestDb testDb = new(database.ConnectionString);

        await using (KapwaDbContext db = database.CreateDbContext())
        {
            db.Memos.Add(new() { Title = "Joséphum", Text = "Son of the Fisherman", SearchText = "wrong", CreatedAt = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync(ct);
        }

        await using (KapwaDbContext db = database.CreateDbContext())
        {
            await AssertCorrectsAsync(1, db, ct);
        }

        Assert.Equal(1, await testDb.CountAsync("""SELECT count(*) FROM "Memos" WHERE "SearchText" = @text""", ct, ("text", "josephum son of the fisherman")));
    }

    // Runs the refresh, which corrects this many search texts and leaves none for a second run.
    private static async Task AssertCorrectsAsync(int count, KapwaDbContext db, CancellationToken ct)
    {
        Assert.Equal(count, await SearchTextRefresh.RunAsync(db, ct));
        Assert.Equal(0, await SearchTextRefresh.RunAsync(db, ct));
    }
}

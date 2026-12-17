using Kapwa.Core;
using Kapwa.Core.Conclusions;
using Kapwa.Core.Model;
using Kapwa.Core.Services;

using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Kapwa.Tests;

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
            await scope.ServiceProvider.GetRequiredService<ConclusionService>().CreateAsync(
                new Actor(editor.Id, editor.UserName!, "test"),
                new NewConclusion("person", new NewPerson("Ravi शर्मा", "male", [new NewNamePart("given", "Ravi"), new NewNamePart("paternal_surname", "शर्मा")])),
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
            Assert.Equal(1, await SearchTextRefresh.RunAsync(db, ct));
            Assert.Equal(0, await SearchTextRefresh.RunAsync(db, ct));
        }

        // Corrected without an audit row or a new version: search text is derived, not something anyone wrote.
        Assert.Equal(1, await testDb.CountAsync("""SELECT count(*) FROM "NameParts" WHERE "SearchText" = @text AND "Version" = 1""", ct, ("text", sharma)));
        Assert.Equal(audited, await testDb.CountAsync("""SELECT count(*) FROM "AuditEntries" """, ct));
    }
}

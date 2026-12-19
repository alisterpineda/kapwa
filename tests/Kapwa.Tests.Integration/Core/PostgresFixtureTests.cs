using Kapwa.Core;
using Kapwa.Core.Model;

using Xunit;

namespace Kapwa.Tests.Integration.Core;

public class PostgresFixtureTests(PostgresFixture postgres)
{
    [Fact]
    public async Task A_migrated_database_holds_the_schema_and_none_of_another_databases_rows()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        TestDatabase first = await postgres.CreateMigratedDatabaseAsync();
        TestDatabase second = await postgres.CreateMigratedDatabaseAsync();

        await using (KapwaDbContext db = first.CreateDbContext())
        {
            db.Users.Add(new User { UserName = "ana", NormalizedUserName = "ANA", CreatedAt = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync(ct);
        }

        Assert.Equal(1, await new TestDb(first.ConnectionString).CountUsersAsync(ct));
        Assert.Equal(0, await new TestDb(second.ConnectionString).CountUsersAsync(ct));
    }
}
using Kapwa.Core;
using Kapwa.Core.Model;

using Xunit;

namespace Kapwa.Tests;

public class SchemaTests(PostgresFixture postgres)
{
    [Fact]
    public async Task Users_and_trees_are_stored_with_version_7_uuid_keys()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        User user = new() { UserName = $"user-{Guid.NewGuid()}", CreatedAt = DateTimeOffset.UtcNow };
        Tree tree = new() { Name = "Home", OwnerUserId = user.Id, CreatedAt = DateTimeOffset.UtcNow };

        await using (KapwaDbContext db = postgres.CreateDbContext())
        {
            db.Users.Add(user);
            db.Trees.Add(tree);
            await db.SaveChangesAsync(ct);
        }

        Assert.Equal(7, user.Id.Version);
        Assert.Equal(7, tree.Id.Version);

        TestDb testDb = new(postgres.ConnectionString);
        Assert.Equal(1, await testDb.CountAsync("""SELECT count(*) FROM "Users" WHERE "Id" = @id""", ct, ("id", user.Id)));
        Assert.Equal(1, await testDb.CountAsync("""SELECT count(*) FROM "Trees" WHERE "Id" = @id""", ct, ("id", tree.Id)));
        Assert.Equal(
            2,
            await testDb.CountAsync(
                """
                SELECT count(*) FROM information_schema.columns
                WHERE table_name IN ('Users', 'Trees') AND column_name = 'Id' AND data_type = 'uuid'
                """,
                ct));
    }
}
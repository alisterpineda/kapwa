using Kapwa.Core;
using Kapwa.Core.Settings;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Kapwa.Tests.Integration.Core;

public class UserPreferencesTests(PostgresFixture postgres)
{
    [Fact]
    public async Task Each_user_has_their_own_preferences_and_an_area_reads_its_defaults_until_set()
    {
        TestDatabase database = await postgres.CreateMigratedDatabaseAsync();
        CancellationToken ct = TestContext.Current.CancellationToken;
        TestDb testDb = new(database.ConnectionString);
        await using ServiceProvider provider = TestServices.Build(database.ConnectionString);
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        Guid one = (await TestActors.CreateAsync(scope.ServiceProvider, "one", ct)).UserId;
        Guid other = (await TestActors.CreateAsync(scope.ServiceProvider, "other", ct)).UserId;
        UserPreferences preferences = scope.ServiceProvider.GetRequiredService<UserPreferences>();

        Assert.Null((await preferences.GetAsync<SelfPreferences>(one, ct)).PersonId);

        Guid first = Guid.NewGuid();
        await preferences.UpdateAsync<SelfPreferences>(one, self => self.PersonId = first, ct);
        Assert.Equal(first, (await preferences.GetAsync<SelfPreferences>(one, ct)).PersonId);

        Guid second = Guid.NewGuid();
        await preferences.UpdateAsync<SelfPreferences>(one, self => self.PersonId = second, ct);
        Assert.Equal(second, (await preferences.GetAsync<SelfPreferences>(one, ct)).PersonId);
        Assert.Null((await preferences.GetAsync<SelfPreferences>(other, ct)).PersonId);
        Assert.Equal(1, await testDb.CountAsync("""SELECT count(*) FROM "UserPreferences" """, ct));

        await using (KapwaDbContext read = database.CreateDbContext())
        {
            Assert.Equal(0, await read.AuditEntries.CountAsync(ct));
        }

        await testDb.ExecuteAsync($$"""UPDATE "UserPreferences" SET "Value" = '{"personId":"{{first}}","retired":1}'::jsonb""", ct);
        await using AsyncServiceScope fresh = provider.CreateAsyncScope();
        Assert.Equal(first, (await fresh.ServiceProvider.GetRequiredService<UserPreferences>().GetAsync<SelfPreferences>(one, ct)).PersonId);

        await testDb.ExecuteAsync($"""DELETE FROM "Users" WHERE "Id" = '{one}'""", ct);
        Assert.Equal(0, await testDb.CountAsync("""SELECT count(*) FROM "UserPreferences" """, ct));
    }
}

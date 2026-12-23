using Kapwa.Core;
using Kapwa.Core.Issues;
using Kapwa.Core.Model;
using Kapwa.Core.Services;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Kapwa.Tests.Integration.Core;

public class IssueCheckTests(PostgresFixture postgres)
{
    [Fact]
    public async Task A_check_stores_what_it_finds_and_writes_only_what_changed()
    {
        TestDatabase database = await postgres.CreateMigratedDatabaseAsync();
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using ServiceProvider provider = TestServices.Build(database.ConnectionString);
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        TestCreates creates = new(scope.ServiceProvider);
        Actor actor = await TestActors.CreateAsync(scope.ServiceProvider, $"owner-{Guid.NewGuid():N}", ct);

        async Task<Guid> FactAsync(Guid person, string type, string date) =>
            (await creates.FactAsync(actor, new NewFact(type, [new NewFactParticipant(person, "child")], Date: date), ct)).FactId;

        // A baptism before the birth, for two people.
        async Task<(Guid Person, Guid Baptism)> BaptisedEarlyAsync(string name, string born, string baptised)
        {
            Guid person = (await creates.PersonAsync(actor, new NewPerson(name, "unknown"), ct)).PersonId;
            await FactAsync(person, "birth", born);
            return (person, await FactAsync(person, "baptism", baptised));
        }

        (Guid first, Guid firstBaptism) = await BaptisedEarlyAsync("Pedro Reyes", "1892", "1890");
        (Guid second, _) = await BaptisedEarlyAsync("Ana Cruz", "1882", "1880");

        async Task<bool> CheckAsync()
        {
            await using AsyncServiceScope check = provider.CreateAsyncScope();
            return await check.ServiceProvider.GetRequiredService<IssueCheck>().RunAsync(ct);
        }

        async Task<Dictionary<Guid, StoredIssue>> StoredAsync()
        {
            await using KapwaDbContext db = database.CreateDbContext();
            return await db.StoredIssues.AsNoTracking().Include(i => i.Records).ToDictionaryAsync(i => i.RecordId, ct);
        }

        async Task DateBaptismAsync(string date)
        {
            await using AsyncServiceScope write = provider.CreateAsyncScope();
            await TestWrites.RunAsync(
                write.ServiceProvider, actor, (writes, token) => writes.UpdateFactAsync(firstBaptism, null, date, null, null, token), ct);
        }

        Assert.True(await CheckAsync());
        Dictionary<Guid, StoredIssue> found = await StoredAsync();
        Assert.Equal(new[] { first, second }.Order(), found.Keys.Order());
        Assert.All(found.Values, i => Assert.Equal(7, i.Id.Version));

        Assert.False(await CheckAsync());

        await DateBaptismAsync("1889");
        Assert.True(await CheckAsync());
        Dictionary<Guid, StoredIssue> redated = await StoredAsync();
        Assert.Equal("1889", redated[first].Date);
        Assert.NotEqual(found[first].Fingerprint, redated[first].Fingerprint);
        Assert.Equal(found[first].Id, redated[first].Id);
        Assert.Equal(found[second].Records.Select(r => r.Id), redated[second].Records.Select(r => r.Id));

        await DateBaptismAsync("1893");
        Assert.True(await CheckAsync());
        Assert.Equal(second, Assert.Single(await StoredAsync()).Key);
    }
}

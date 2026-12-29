using Kapwa.Core;
using Kapwa.Core.Reads;
using Kapwa.Core.Services;

using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Kapwa.Tests.Integration.Core;

public class LifeStatusTests(PostgresFixture postgres)
{
    [Fact]
    public async Task Living_is_read_from_own_death_burial_birth_and_baptism_facts()
    {
        TestDatabase database = await postgres.CreateMigratedDatabaseAsync();
        CancellationToken ct = TestContext.Current.CancellationToken;
        TestClock clock = new() { UtcNow = new DateTimeOffset(2026, 12, 15, 0, 0, 0, TimeSpan.Zero) };
        await using ServiceProvider provider = TestServices.Build(database.ConnectionString, s => s.AddSingleton<TimeProvider>(clock));
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        IServiceProvider services = scope.ServiceProvider;
        Actor actor = await TestActors.CreateAsync(services, "life-editor", ct);

        Guid parentOnly = await TestTrees.AddPersonAsync(services, actor, "Parent Only Person", "male", ct);
        Guid buried = await TestTrees.AddPersonAsync(services, actor, "Buried Person", "male", ct);
        Guid between = await TestTrees.AddPersonAsync(services, actor, "Between Person", "female", ct);
        Guid after = await TestTrees.AddPersonAsync(services, actor, "After Person", "female", ct);
        Guid both = await TestTrees.AddPersonAsync(services, actor, "Both Person", "female", ct);
        Guid before = await TestTrees.AddPersonAsync(services, actor, "Before Person", "male", ct);
        Guid died = await TestTrees.AddPersonAsync(services, actor, "Died Person", "male", ct);

        await TestWrites.RunAsync(
            services,
            actor,
            async (writes, token) =>
            {
                async Task Add(Guid person, string type, string? date, string role)
                {
                    Guid fact = await writes.CreateFactAsync(type, null, null, date, null, 0, null, token);
                    await writes.CreateFactParticipantAsync(fact, person, role, null, token);
                }

                await Add(parentOnly, "birth", "1700", "parent");
                await Add(buried, "burial", null, "subject");
                await Add(between, "birth", "between 1900 and 1920", "child");
                await Add(after, "birth", "after 1850", "child");
                await Add(both, "birth", "1905", "child");
                await Add(both, "baptism", "1950", "child");
                await Add(before, "birth", "before 1910", "child");
                await Add(died, "death", "1990", "subject");
                await Add(died, "birth", "1700", "child");
            },
            ct);

        PersonService persons = services.GetRequiredService<PersonService>();
        Dictionary<Guid, LifeStatusView?> expected = new()
        {
            [parentOnly] = new("unknown", "no_dates", null),
            [buried] = new("deceased", "burial", null),
            [between] = new("living", "birth", 1920),
            [after] = new("unknown", "no_dates", null),
            [both] = new("living", "baptism", 1950),
            [before] = new("deceased", "birth", 1910),
            [died] = new("deceased", "death", null),
        };

        foreach ((Guid id, LifeStatusView? status) in expected)
        {
            Assert.Equal(status, (await persons.GetAsync(actor, id, ct))!.LifeStatus);
        }

        SearchService search = services.GetRequiredService<SearchService>();
        SearchResult found = await search.SearchAsync(actor, "person", "person", 50, ct);
        Assert.Equal(expected.Count, found.Results.Count);
        foreach (SearchHit hit in found.Results)
        {
            Assert.Equal(expected[hit.Id], hit.LifeStatus);
        }

        SearchResult recent = await services.GetRequiredService<BrowseService>().RecentPersonsAsync(actor, 50, ct);
        Assert.Equal(expected.Count, recent.Results.Count);
        foreach (SearchHit hit in recent.Results)
        {
            Assert.Equal(expected[hit.Id], hit.LifeStatus);
        }
    }
}

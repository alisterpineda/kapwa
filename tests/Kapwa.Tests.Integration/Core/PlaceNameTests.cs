using Kapwa.Core;
using Kapwa.Core.Services;
using Kapwa.Core.Writes;

using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Kapwa.Tests.Integration.Core;

public class PlaceNameTests(PostgresFixture postgres)
{
    [Fact]
    public async Task A_place_name_that_repeats_one_of_the_place_s_own_names_is_refused_but_another_place_may_share_it()
    {
        TestDatabase database = await postgres.CreateMigratedDatabaseAsync();
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using ServiceProvider provider = TestServices.Build(database.ConnectionString);
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        UserService users = scope.ServiceProvider.GetRequiredService<UserService>();
        string id = Guid.NewGuid().ToString("N");
        await users.CreateAsync($"owner-{id}", ct);
        Actor actor = await TestActors.ForUserAsync(scope.ServiceProvider, $"owner-{id}", ct);

        Task<Guid> Run(Func<TreeWrites, CancellationToken, Task> work) => TestWrites.RunAsync(scope.ServiceProvider, actor, work, ct);

        async Task RefusedAsync(Func<TreeWrites, CancellationToken, Task> work)
        {
            WriteRejectedException ex = await Assert.ThrowsAsync<WriteRejectedException>(() => Run(work));
            Assert.Equal("duplicate_place_name", ex.Code);
        }

        Guid maribojoc = default;
        Guid loon = default;
        await Run(async (writes, token) =>
        {
            maribojoc = await writes.CreatePlaceAsync("Maribojoc", null, null, null, null, token);
            loon = await writes.CreatePlaceAsync("Loon", null, null, null, null, token);
        });

        Guid alternative = default;
        await Run(async (writes, token) => alternative = await writes.CreatePlaceNameAsync(maribojoc, "Malabojoc", 0, token));
        await RefusedAsync((writes, token) => writes.CreatePlaceNameAsync(maribojoc, "malabójoc", 1, token));
        await RefusedAsync((writes, token) => writes.CreatePlaceNameAsync(maribojoc, "MARIBOJOC", 1, token));
        await Run((writes, token) => writes.CreatePlaceNameAsync(loon, "Malabojoc", 0, token));

        await RefusedAsync((writes, token) => writes.UpdatePlaceAsync(maribojoc, "Malabojoc", null, null, null, null, token));
        await Run((writes, token) => writes.UpdatePlaceAsync(maribojoc, "Maribojoc", loon, null, null, null, token));
        await Run((writes, token) => writes.UpdatePlaceAsync(maribojoc, "Maribojóc", loon, null, null, null, token));

        await Run((writes, token) => writes.DeleteAsync("place_name", alternative, token));
        await Run((writes, token) => writes.CreatePlaceNameAsync(maribojoc, "Malabojoc", 0, token));
    }
}

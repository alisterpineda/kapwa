using Kapwa.Core;
using Kapwa.Core.Batches;
using Kapwa.Core.Services;

using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Kapwa.Tests;

public class PlaceNameTests(PostgresFixture postgres)
{
    [Fact]
    public async Task A_place_name_that_repeats_one_of_the_place_s_own_names_is_refused_but_another_place_may_share_it()
    {
        TestDatabase database = await postgres.CreateMigratedDatabaseAsync();
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using ServiceProvider provider = TestServices.Build(database.ConnectionString);
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        BatchExecutor executor = scope.ServiceProvider.GetRequiredService<BatchExecutor>();
        UserService users = scope.ServiceProvider.GetRequiredService<UserService>();
        string id = Guid.NewGuid().ToString("N");
        await users.CreateAsync($"owner-{id}", ct);
        Actor actor = await TestActors.ForUserAsync(scope.ServiceProvider, $"owner-{id}", ct);

        static RecordRef Id(Guid value) => new(value, null);

        Task<BatchResult> Run(params BatchOperation[] operations) =>
            executor.ExecuteAsync(actor, new BatchRequest(operations), ct);

        async Task RefusedAsync(BatchOperation operation)
        {
            BatchRejectedException ex = await Assert.ThrowsAsync<BatchRejectedException>(() => Run(operation));
            Assert.Equal("duplicate_place_name", ex.Code);
        }

        BatchResult made = await Run(
            new CreatePlaceOperation("maribojoc", "Maribojoc", null),
            new CreatePlaceOperation("loon", "Loon", null));
        Guid maribojoc = made.Results.Single(r => r.Ref == "maribojoc").RecordId;
        Guid loon = made.Results.Single(r => r.Ref == "loon").RecordId;

        BatchResult alternative = await Run(new CreatePlaceNameOperation(null, Id(maribojoc), "Malabojoc", 0));
        await RefusedAsync(new CreatePlaceNameOperation(null, Id(maribojoc), "malabójoc", 1));
        await RefusedAsync(new CreatePlaceNameOperation(null, Id(maribojoc), "MARIBOJOC", 1));
        await Run(new CreatePlaceNameOperation(null, Id(loon), "Malabojoc", 0));

        await RefusedAsync(new UpdatePlaceOperation(null, Id(maribojoc), "Malabojoc", null));
        await Run(new UpdatePlaceOperation(null, Id(maribojoc), "Maribojoc", Id(loon)));
        await Run(new UpdatePlaceOperation(null, Id(maribojoc), "Maribojóc", Id(loon)));

        await Run(new DeleteRecordOperation(null, "place_name", Id(alternative.Results[0].RecordId)));
        await Run(new CreatePlaceNameOperation(null, Id(maribojoc), "Malabojoc", 0));
    }
}

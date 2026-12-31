using Kapwa.Core;
using Kapwa.Core.Model;
using Kapwa.Core.Services;
using Kapwa.Core.Writes;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Kapwa.Tests.Integration.Core;

public class PlaceMergeBatchTests(PostgresFixture postgres)
{
    [Fact]
    public async Task A_place_is_merged_only_once_nothing_is_left_in_it_and_its_row_is_audited_as_a_merge()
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

        Task RefusedAsync(string code, Func<TreeWrites, CancellationToken, Task> work) =>
            WriteAssert.RejectedAsync(scope.ServiceProvider, actor, work, code, ct);

        Guid a = Guid.Empty;
        Guid b = Guid.Empty;
        Guid child = Guid.Empty;
        Guid fact = Guid.Empty;
        await Run(async (writes, ct) =>
        {
            a = await writes.CreatePlaceAsync("Maribojoc", null, null, null, null, ct);
            b = await writes.CreatePlaceAsync("Malabojoc", null, null, null, null, ct);
            child = await writes.CreatePlaceAsync("Jandig", b, null, null, null, ct);
            fact = await writes.CreateFactAsync("baptism", null, null, null, b, 0, null, ct);
        });

        await RefusedAsync("record_in_use", (writes, ct) => writes.MergePlaceAsync(b, a, ct));
        await RefusedAsync("invalid_merge", (writes, ct) => writes.MergePlaceAsync(a, a, ct));
        await RefusedAsync("invalid_merge", (writes, ct) => writes.MergePlaceAsync(b, child, ct));

        Guid bName = Guid.Empty;
        await Run(async (writes, ct) => bName = await writes.CreatePlaceNameAsync(b, "Mariboxoc", 0, ct));
        await Run((writes, ct) => writes.CreatePlaceNameAsync(a, "mariboxóc", 0, ct));
        await RefusedAsync("duplicate_place_name", (writes, ct) => writes.MovePlaceNameAsync(bName, a, 1, ct));

        await Run((writes, ct) => writes.MovePlaceNameAsync(bName, b, 3, ct));
        await Run((writes, ct) => writes.MoveFactPlaceAsync(fact, a, ct));
        await Run((writes, ct) => writes.MovePlaceAsync(child, a, ct));
        await RefusedAsync("invalid_parent", (writes, ct) => writes.MovePlaceAsync(a, child, ct));
        await RefusedAsync("record_in_use", (writes, ct) => writes.MergePlaceAsync(b, a, ct));

        await Run((writes, ct) => writes.DeleteAsync("place_name", bName, ct));
        Guid mergedBatchId = await Run((writes, ct) => writes.MergePlaceAsync(b, a, ct));
        Assert.Equal(AuditOperationType.Merge, (await ReadAuditAsync(mergedBatchId)).OperationType);

        await RefusedAsync("place_merged", (writes, ct) => writes.MergePlaceAsync(b, a, ct));

        await using KapwaDbContext read = database.CreateDbContext();
        Assert.False(await read.Places.AnyAsync(p => p.Id == b, ct));
        Place row = await read.Places.IgnoreQueryFilters().SingleAsync(p => p.Id == b, ct);
        Assert.Equal(a, row.MergedIntoPlaceId);
        Assert.NotNull(row.DeletedAt);
        Assert.Equal(a, (await read.Facts.SingleAsync(f => f.Id == fact, ct)).PlaceId);
        Assert.Equal(a, (await read.Places.SingleAsync(p => p.Id == child, ct)).ParentPlaceId);

        AuditEntry audit = await read.AuditEntries.SingleAsync(e => e.RecordId == b && e.OperationType == AuditOperationType.Merge, ct);
        Assert.Contains("mergedIntoPlaceId", audit.After);
        Assert.Contains("deletedAt", audit.After);
        Assert.Contains("Malabojoc", audit.Before);

        AuditEntry moved = await read.AuditEntries.SingleAsync(e => e.RecordId == fact && e.OperationType == AuditOperationType.Update, ct);
        Assert.Contains(a.ToString(), moved.After);

        async Task<AuditEntry> ReadAuditAsync(Guid batchId)
        {
            await using KapwaDbContext db = database.CreateDbContext();
            return await db.AuditEntries.SingleAsync(e => e.BatchId == batchId, ct);
        }
    }

    [Fact]
    public async Task A_place_with_more_facts_than_a_batch_may_hold_is_merged_in_one_write()
    {
        TestDatabase database = await postgres.CreateMigratedDatabaseAsync();
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using ServiceProvider provider = TestServices.Build(database.ConnectionString);
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        PlaceService places = scope.ServiceProvider.GetRequiredService<PlaceService>();
        UserService users = scope.ServiceProvider.GetRequiredService<UserService>();
        string id = Guid.NewGuid().ToString("N");
        await users.CreateAsync($"owner-{id}", ct);
        Actor actor = await TestActors.ForUserAsync(scope.ServiceProvider, $"owner-{id}", ct);

        Guid a = Guid.Empty;
        Guid b = Guid.Empty;
        const int factCount = 201;
        await TestWrites.RunAsync(
            scope.ServiceProvider,
            actor,
            async (writes, ct) =>
            {
                a = await writes.CreatePlaceAsync("Maribojoc", null, null, null, null, ct);
                b = await writes.CreatePlaceAsync("Malabojoc", null, null, null, null, ct);
                for (int created = 0; created < factCount; created++)
                {
                    await writes.CreateFactAsync("baptism", null, null, null, b, 0, null, ct);
                }
            },
            ct);

        await places.MergeAsync(actor, b, a, ct);

        await using KapwaDbContext read = database.CreateDbContext();
        Assert.Equal(factCount, await read.Facts.CountAsync(f => f.PlaceId == a, ct));
        Assert.Equal(0, await read.Facts.CountAsync(f => f.PlaceId == b, ct));
        Assert.Equal(a, (await read.Places.IgnoreQueryFilters().SingleAsync(p => p.Id == b, ct)).MergedIntoPlaceId);
    }
}

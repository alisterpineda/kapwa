using Kapwa.Core;
using Kapwa.Core.Batches;
using Kapwa.Core.Model;
using Kapwa.Core.Services;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Kapwa.Tests;

public class PlaceMergeBatchTests(PostgresFixture postgres)
{
    private static RecordRef Id(Guid value) => new(value, null);

    [Fact]
    public async Task A_place_is_merged_only_once_nothing_is_left_in_it_and_its_row_is_audited_as_a_merge()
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

        Task<BatchResult> Run(params BatchOperation[] operations) =>
            executor.ExecuteAsync(actor, new BatchRequest(operations), ct);

        async Task RefusedAsync(string code, params BatchOperation[] operations)
        {
            BatchRejectedException ex = await Assert.ThrowsAsync<BatchRejectedException>(() => Run(operations));
            Assert.Equal(code, ex.Code);
        }

        BatchResult made = await Run(
            new CreatePlaceOperation("a", "Maribojoc", null),
            new CreatePlaceOperation("b", "Malabojoc", null),
            new CreatePlaceOperation("child", "Jandig", new RecordRef(null, "b")),
            new CreateFactOperation("fact", "baptism", null, null, Place: new RecordRef(null, "b")));
        Guid a = made.Results.Single(r => r.Ref == "a").RecordId;
        Guid b = made.Results.Single(r => r.Ref == "b").RecordId;
        Guid child = made.Results.Single(r => r.Ref == "child").RecordId;
        Guid fact = made.Results.Single(r => r.Ref == "fact").RecordId;

        await RefusedAsync("record_in_use", new MergePlaceOperation(null, Id(b), Id(a)));
        await RefusedAsync("invalid_merge", new MergePlaceOperation(null, Id(a), Id(a)));
        await RefusedAsync("invalid_merge", new MergePlaceOperation(null, Id(b), Id(child)));

        BatchResult name = await Run(new CreatePlaceNameOperation(null, Id(b), "Mariboxoc", 0));
        Guid bName = name.Results.Single().RecordId;
        await Run(new CreatePlaceNameOperation(null, Id(a), "mariboxóc", 0));
        await RefusedAsync("duplicate_place_name", new MovePlaceNameOperation(null, Id(bName), Id(a), 1));

        await Run(new MovePlaceNameOperation(null, Id(bName), Id(b), 3));
        await Run(new MoveFactPlaceOperation(null, Id(fact), Id(a)));
        await Run(new MovePlaceOperation(null, Id(child), Id(a)));
        await RefusedAsync("invalid_parent", new MovePlaceOperation(null, Id(a), Id(child)));
        await RefusedAsync("record_in_use", new MergePlaceOperation(null, Id(b), Id(a)));

        await Run(new DeleteRecordOperation(null, "place_name", Id(bName)));
        BatchResult merged = await Run(new MergePlaceOperation(null, Id(b), Id(a)));
        Assert.Equal(AuditOperationType.Merge, (await ReadAuditAsync(merged.BatchId)).OperationType);

        await RefusedAsync("place_merged", new MergePlaceOperation(null, Id(b), Id(a)));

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
        BatchExecutor executor = scope.ServiceProvider.GetRequiredService<BatchExecutor>();
        PlaceService places = scope.ServiceProvider.GetRequiredService<PlaceService>();
        UserService users = scope.ServiceProvider.GetRequiredService<UserService>();
        string id = Guid.NewGuid().ToString("N");
        await users.CreateAsync($"owner-{id}", ct);
        Actor actor = await TestActors.ForUserAsync(scope.ServiceProvider, $"owner-{id}", ct);

        BatchResult made = await executor.ExecuteAsync(actor, new BatchRequest([new CreatePlaceOperation("a", "Maribojoc", null), new CreatePlaceOperation("b", "Malabojoc", null)]), ct);
        Guid a = made.Results.Single(r => r.Ref == "a").RecordId;
        Guid b = made.Results.Single(r => r.Ref == "b").RecordId;

        const int factCount = 201;
        for (int created = 0; created < factCount; created += 200)
        {
            BatchOperation[] operations = Enumerable.Range(0, Math.Min(200, factCount - created))
                .Select(_ => (BatchOperation)new CreateFactOperation(null, "baptism", null, null, Place: Id(b)))
                .ToArray();
            await executor.ExecuteAsync(actor, new BatchRequest(operations), ct);
        }

        BatchOperation[] tooMany = Enumerable.Range(0, factCount)
            .Select(_ => (BatchOperation)new CreateFactOperation(null, "baptism", null, null, Place: Id(b)))
            .ToArray();
        BatchRejectedException capped = await Assert.ThrowsAsync<BatchRejectedException>(() => executor.ExecuteAsync(actor, new BatchRequest(tooMany), ct));
        Assert.Equal("too_many_operations", capped.Code);

        await places.MergeAsync(actor, b, a, ct);

        await using KapwaDbContext read = database.CreateDbContext();
        Assert.Equal(factCount, await read.Facts.CountAsync(f => f.PlaceId == a, ct));
        Assert.Equal(0, await read.Facts.CountAsync(f => f.PlaceId == b, ct));
        Assert.Equal(a, (await read.Places.IgnoreQueryFilters().SingleAsync(p => p.Id == b, ct)).MergedIntoPlaceId);
    }
}

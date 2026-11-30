using Kapwa.Core;
using Kapwa.Core.Batches;
using Kapwa.Core.Model;
using Kapwa.Core.Services;

using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Kapwa.Tests;

public class IdempotencyTests(PostgresFixture postgres)
{
    [Fact]
    public async Task Idempotency_key_replays_for_the_same_client_and_payload_and_rejects_a_different_payload()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using ServiceProvider provider = TestServices.Build(postgres.ConnectionString);
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        BatchExecutor executor = scope.ServiceProvider.GetRequiredService<BatchExecutor>();
        UserService users = scope.ServiceProvider.GetRequiredService<UserService>();
        TestDb testDb = new(postgres.ConnectionString);
        string id = Guid.NewGuid().ToString("N");
        string key = $"key-{id}";

        await users.CreateAsync($"owner-{id}", ct);
        await users.CreateAsync($"other-{id}", ct);
        Actor actor = await TestActors.ReadWriteAsync(scope.ServiceProvider, $"owner-{id}", ct);
        Actor secondClient = await TestActors.ReadWriteAsync(scope.ServiceProvider, $"owner-{id}", ct);
        Actor otherUser = await TestActors.ReadWriteAsync(scope.ServiceProvider, $"other-{id}", ct);
        Assert.NotEqual(actor.ClientId, secondClient.ClientId);

        BatchRequest createA = new(null, [new CreateTreeOperation("t", $"A-{id}")], key);
        BatchResult first = await executor.ExecuteAsync(actor, createA, ct);
        BatchResult replay = await executor.ExecuteAsync(actor, createA, ct);
        Assert.Equal(first.BatchId, replay.BatchId);
        Assert.Equal(first.TreeId, replay.TreeId);
        Assert.Equal(first.Results, replay.Results);
        Assert.Equal(1, await testDb.CountTreesNamedAsync($"A-{id}", ct));

        BatchRejectedException conflict = await Assert.ThrowsAsync<BatchRejectedException>(
            () => executor.ExecuteAsync(actor, new BatchRequest(null, [new CreateTreeOperation("t", $"B-{id}")], key), ct));
        Assert.Equal("idempotency_conflict", conflict.Code);
        Assert.Equal(0, await testDb.CountTreesNamedAsync($"B-{id}", ct));

        BatchResult fromSecondClient = await executor.ExecuteAsync(secondClient, createA, ct);
        Assert.NotEqual(first.TreeId, fromSecondClient.TreeId);
        BatchResult fromOtherUser = await executor.ExecuteAsync(otherUser, createA, ct);
        Assert.NotEqual(first.TreeId, fromOtherUser.TreeId);
        Assert.Equal(3, await testDb.CountTreesNamedAsync($"A-{id}", ct));

        string retryKey = $"retry-{id}";
        BatchRejectedException rejected = await Assert.ThrowsAsync<BatchRejectedException>(
            () => executor.ExecuteAsync(
                actor,
                new BatchRequest(null, [new CreateTreeOperation("t", $"X-{id}"), new RenameTreeOperation(null, new RecordRef(null, "missing"), $"Y-{id}")], retryKey),
                ct));
        Assert.Equal("unknown_ref", rejected.Code);
        BatchResult retried = await executor.ExecuteAsync(actor, new BatchRequest(null, [new CreateTreeOperation("t", $"C-{id}")], retryKey), ct);
        Assert.Equal(1, await testDb.CountTreesNamedAsync($"C-{id}", ct));
        Assert.Single(retried.Results);

        string longKey = $"{id}-{new string('k', 300)}";
        BatchRequest createLong = new(null, [new CreateTreeOperation("t", $"L-{id}")], longKey);
        BatchResult longFirst = await executor.ExecuteAsync(actor, createLong, ct);
        BatchResult longReplay = await executor.ExecuteAsync(actor, createLong, ct);
        Assert.Equal(longFirst.TreeId, longReplay.TreeId);
        Assert.Equal(1, await testDb.CountTreesNamedAsync($"L-{id}", ct));
    }
}
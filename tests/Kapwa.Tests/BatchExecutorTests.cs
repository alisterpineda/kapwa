using System.Data.Common;
using System.Text.Json;

using Kapwa.Core;
using Kapwa.Core.Batches;
using Kapwa.Core.Model;
using Kapwa.Core.Services;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Kapwa.Tests;

public class BatchExecutorTests(PostgresFixture postgres)
{
    [Fact]
    public async Task Batch_applies_up_to_200_operations_in_order_and_writes_nothing_when_rejected()
    {
        TestDatabase database = await postgres.CreateMigratedDatabaseAsync();
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using ServiceProvider provider = TestServices.Build(database.ConnectionString);
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        BatchExecutor executor = scope.ServiceProvider.GetRequiredService<BatchExecutor>();
        TestDb testDb = new(database.ConnectionString);
        string id = Guid.NewGuid().ToString("N");

        Actor actor = await CreateActorAsync(scope, $"owner-{id}", ct);

        // (a) 200 operations apply in order.
        List<BatchOperation> ok = [new CreateSourceOperation("s", $"a-first-{id}")];
        for (int i = 1; i < 200; i++)
        {
            ok.Add(new UpdateSourceOperation(null, new RecordRef(null, "s"), i == 199 ? $"a-Z-{id}" : $"a-{i}-{id}"));
        }

        BatchResult result = await executor.ExecuteAsync(actor, new BatchRequest(ok), ct);
        Assert.Equal(200, result.Results.Count);
        await using (KapwaDbContext read = database.CreateDbContext())
        {
            Assert.Equal($"a-Z-{id}", (await read.Sources.SingleAsync(ct)).Title);
        }

        // (b) 201 operations are rejected and nothing is written.
        List<BatchOperation> tooMany = [new CreateSourceOperation("s", $"b-first-{id}")];
        for (int i = 0; i < 200; i++)
        {
            tooMany.Add(new UpdateSourceOperation(null, new RecordRef(null, "s"), $"b-{i}-{id}"));
        }

        await AssertRejectedAsync(executor, actor, new BatchRequest(tooMany), "too_many_operations", ct);
        Assert.Equal(0, await testDb.CountSourcesTitledAsync($"b-first-{id}", ct));
        Assert.Equal(0, await testDb.CountSourcesTitledAsync($"b-199-{id}", ct));

        // (c) a reference to a record that is not created earlier is rejected.
        await AssertRejectedAsync(
            executor,
            actor,
            new BatchRequest([new CreateSourceOperation("s", $"c-{id}"), new UpdateSourceOperation(null, new RecordRef(null, "missing"), $"c-renamed-{id}")]),
            "unknown_ref",
            ct);
        Assert.Equal(0, await testDb.CountSourcesTitledAsync($"c-{id}", ct));

        // (f) a failed batch leaves nothing behind for a later save on the same context.
        await AssertRejectedAsync(
            executor,
            actor,
            new BatchRequest([new CreateSourceOperation(null, $"f-{id}"), new UpdateSourceOperation(null, new RecordRef(Guid.CreateVersion7(), null), $"f-renamed-{id}")]),
            "record_not_found",
            ct);
        await executor.ExecuteAsync(actor, new BatchRequest([new CreateSourceOperation(null, $"g-{id}")]), ct);
        Assert.Equal(0, await testDb.CountSourcesTitledAsync($"f-{id}", ct));
        Assert.Equal(1, await testDb.CountSourcesTitledAsync($"g-{id}", ct));
    }

    [Fact]
    public async Task A_failed_rollback_still_reports_the_rejection_and_leaves_nothing_to_save()
    {
        TestDatabase database = await postgres.CreateMigratedDatabaseAsync();
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using ServiceProvider provider = TestServices.Build(
            database.ConnectionString,
            services => services.AddDbContext<KapwaDbContext>(
                options => options.UseNpgsql(database.ConnectionString).AddInterceptors(new FailingRollback())));
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        BatchExecutor executor = scope.ServiceProvider.GetRequiredService<BatchExecutor>();
        KapwaDbContext db = scope.ServiceProvider.GetRequiredService<KapwaDbContext>();
        TestDb testDb = new(database.ConnectionString);
        string id = Guid.NewGuid().ToString("N");
        Actor actor = await CreateActorAsync(scope, $"owner-{id}", ct);

        BatchRequest request = new(
            [new CreateSourceOperation(null, $"lost-{id}"), new UpdateSourceOperation(null, new RecordRef(Guid.CreateVersion7(), null), $"renamed-{id}")]);
        await AssertRejectedAsync(executor, actor, request, "record_not_found", ct);

        Assert.Empty(db.ChangeTracker.Entries());
        await db.SaveChangesAsync(ct);
        Assert.Equal(0, await testDb.CountSourcesTitledAsync($"lost-{id}", ct));
    }

    [Fact]
    public async Task Batch_rejects_invalid_idempotency_keys_and_writes_nothing()
    {
        TestDatabase database = await postgres.CreateMigratedDatabaseAsync();
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using ServiceProvider provider = TestServices.Build(database.ConnectionString);
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        BatchExecutor executor = scope.ServiceProvider.GetRequiredService<BatchExecutor>();
        TestDb testDb = new(database.ConnectionString);
        string id = Guid.NewGuid().ToString("N");
        Actor actor = await CreateActorAsync(scope, $"owner-{id}", ct);

        foreach (string badKey in new[] { new string('k', 513), $"nul-\0-{id}" })
        {
            await AssertRejectedAsync(
                executor,
                actor,
                new BatchRequest([new CreateSourceOperation(null, $"keyed-{id}")], badKey),
                "invalid_idempotency_key",
                ct);
        }

        Assert.Equal(0, await testDb.CountSourcesTitledAsync($"keyed-{id}", ct));

        string longestKey = id + new string('k', 512 - id.Length);
        await executor.ExecuteAsync(actor, new BatchRequest([new CreateSourceOperation(null, $"keyed-{id}")], longestKey), ct);
        Assert.Equal(1, await testDb.CountSourcesTitledAsync($"keyed-{id}", ct));
    }

    [Fact]
    public void A_batch_with_a_tree_operation_type_is_not_understood()
    {
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<BatchOperation>("""{"type":"tree.create","ref":null,"name":"x"}"""));
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<BatchOperation>("""{"type":"tree.rename","ref":null,"name":"x"}"""));
        Assert.IsType<CreateRepositoryOperation>(
            JsonSerializer.Deserialize<BatchOperation>("""{"type":"repository.create","ref":null,"name":"x"}"""));
    }

    private sealed class FailingRollback : DbTransactionInterceptor
    {
        public override ValueTask<InterceptionResult> TransactionRollingBackAsync(
            DbTransaction transaction,
            TransactionEventData eventData,
            InterceptionResult result,
            CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("The rollback failed.");
    }

    private static async Task<Actor> CreateActorAsync(AsyncServiceScope scope, string userName, CancellationToken ct)
    {
        UserService users = scope.ServiceProvider.GetRequiredService<UserService>();
        await users.CreateAsync(userName, ct);
        return await TestActors.ReadWriteAsync(scope.ServiceProvider, userName, ct);
    }

    private static async Task AssertRejectedAsync(BatchExecutor executor, Actor actor, BatchRequest request, string code, CancellationToken ct)
    {
        BatchRejectedException ex = await Assert.ThrowsAsync<BatchRejectedException>(() => executor.ExecuteAsync(actor, request, ct));
        Assert.Equal(code, ex.Code);
    }
}
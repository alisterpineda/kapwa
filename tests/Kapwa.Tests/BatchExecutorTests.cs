using System.Data.Common;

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
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using ServiceProvider provider = TestServices.Build(postgres.ConnectionString);
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        BatchExecutor executor = scope.ServiceProvider.GetRequiredService<BatchExecutor>();
        TestDb testDb = new(postgres.ConnectionString);
        string id = Guid.NewGuid().ToString("N");

        Actor actor = await CreateActorAsync(scope, $"owner-{id}", ct);
        Actor other = await CreateActorAsync(scope, $"other-{id}", ct);

        // (a) 200 operations apply in order.
        List<BatchOperation> ok = [new CreateTreeOperation("t", $"a-first-{id}")];
        for (int i = 1; i < 200; i++)
        {
            ok.Add(new RenameTreeOperation(null, new RecordRef(null, "t"), i == 199 ? $"a-Z-{id}" : $"a-{i}-{id}"));
        }

        BatchResult result = await executor.ExecuteAsync(actor, new BatchRequest(null, ok), ct);
        Assert.Equal(200, result.Results.Count);
        await using (KapwaDbContext read = postgres.CreateDbContext())
        {
            read.CurrentTreeId = result.TreeId;
            Assert.Equal($"a-Z-{id}", (await read.Trees.SingleAsync(ct)).Name);
        }

        // (b) 201 operations are rejected and nothing is written.
        List<BatchOperation> tooMany = [new CreateTreeOperation("t", $"b-first-{id}")];
        for (int i = 0; i < 200; i++)
        {
            tooMany.Add(new RenameTreeOperation(null, new RecordRef(null, "t"), $"b-{i}-{id}"));
        }

        await AssertRejectedAsync(executor, actor, new BatchRequest(null, tooMany), "too_many_operations", ct);
        Assert.Equal(0, await testDb.CountTreesNamedAsync($"b-first-{id}", ct));
        Assert.Equal(0, await testDb.CountTreesNamedAsync($"b-199-{id}", ct));

        // (c) a reference to a record that is not created earlier is rejected.
        await AssertRejectedAsync(
            executor,
            actor,
            new BatchRequest(null, [new CreateTreeOperation("t", $"c-{id}"), new RenameTreeOperation(null, new RecordRef(null, "missing"), $"c-renamed-{id}")]),
            "unknown_ref",
            ct);
        Assert.Equal(0, await testDb.CountTreesNamedAsync($"c-{id}", ct));

        // (d) another user's tree is reported as not found.
        BatchResult theirs = await executor.ExecuteAsync(other, new BatchRequest(null, [new CreateTreeOperation(null, $"d-{id}")]), ct);
        await AssertRejectedAsync(
            executor,
            actor,
            new BatchRequest(theirs.TreeId, [new RenameTreeOperation(null, new RecordRef(theirs.TreeId, null), $"d-renamed-{id}")]),
            "tree_not_found",
            ct);
        Assert.Equal(1, await testDb.CountTreesNamedAsync($"d-{id}", ct));
        Assert.Equal(0, await testDb.CountTreesNamedAsync($"d-renamed-{id}", ct));

        // (e) an operation on a tree other than the bound one is rejected.
        BatchResult a = await executor.ExecuteAsync(actor, new BatchRequest(null, [new CreateTreeOperation(null, $"e-a-{id}")]), ct);
        BatchResult b = await executor.ExecuteAsync(actor, new BatchRequest(null, [new CreateTreeOperation(null, $"e-b-{id}")]), ct);
        await AssertRejectedAsync(
            executor,
            actor,
            new BatchRequest(a.TreeId, [new RenameTreeOperation(null, new RecordRef(b.TreeId, null), $"e-renamed-{id}")]),
            "tree_mismatch",
            ct);
        Assert.Equal(1, await testDb.CountTreesNamedAsync($"e-b-{id}", ct));
        Assert.Equal(0, await testDb.CountTreesNamedAsync($"e-renamed-{id}", ct));

        // (f) a failed batch leaves nothing behind for a later save on the same context.
        await AssertRejectedAsync(
            executor,
            actor,
            new BatchRequest(null, [new CreateTreeOperation(null, $"f-{id}"), new RenameTreeOperation(null, new RecordRef(b.TreeId, null), $"f-renamed-{id}")]),
            "tree_mismatch",
            ct);
        await executor.ExecuteAsync(actor, new BatchRequest(null, [new CreateTreeOperation(null, $"g-{id}")]), ct);
        Assert.Equal(0, await testDb.CountTreesNamedAsync($"f-{id}", ct));
        Assert.Equal(1, await testDb.CountTreesNamedAsync($"g-{id}", ct));
        Assert.Equal(1, await testDb.CountTreesNamedAsync($"e-b-{id}", ct));
    }

    [Fact]
    public async Task Renaming_through_a_ref_to_a_record_that_is_not_a_tree_is_refused_as_an_invalid_ref()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using ServiceProvider provider = TestServices.Build(postgres.ConnectionString);
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        BatchExecutor executor = scope.ServiceProvider.GetRequiredService<BatchExecutor>();
        TestDb testDb = new(postgres.ConnectionString);
        string id = Guid.NewGuid().ToString("N");
        Actor actor = await CreateActorAsync(scope, $"owner-{id}", ct);

        BatchRequest request = new(
            null,
            [
                new CreateTreeOperation("t", $"h-{id}"),
                new CreateSourceOperation("s", $"Register {id}", null, null),
                new RenameTreeOperation(null, new RecordRef(null, "s"), $"h-renamed-{id}"),
            ]);
        await AssertRejectedAsync(executor, actor, request, "invalid_ref", ct);

        Assert.Equal(0, await testDb.CountTreesNamedAsync($"h-{id}", ct));
    }

    [Fact]
    public async Task A_failed_rollback_still_reports_the_rejection_and_leaves_nothing_to_save()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using ServiceProvider provider = TestServices.Build(
            postgres.ConnectionString,
            services => services.AddDbContext<KapwaDbContext>(
                options => options.UseNpgsql(postgres.ConnectionString).AddInterceptors(new FailingRollback())));
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        BatchExecutor executor = scope.ServiceProvider.GetRequiredService<BatchExecutor>();
        KapwaDbContext db = scope.ServiceProvider.GetRequiredService<KapwaDbContext>();
        TestDb testDb = new(postgres.ConnectionString);
        string id = Guid.NewGuid().ToString("N");
        Actor actor = await CreateActorAsync(scope, $"owner-{id}", ct);

        BatchRequest request = new(
            null,
            [new CreateTreeOperation(null, $"lost-{id}"), new RenameTreeOperation(null, new RecordRef(Guid.CreateVersion7(), null), $"renamed-{id}")]);
        await AssertRejectedAsync(executor, actor, request, "tree_mismatch", ct);

        Assert.Empty(db.ChangeTracker.Entries());
        await db.SaveChangesAsync(ct);
        Assert.Equal(0, await testDb.CountTreesNamedAsync($"lost-{id}", ct));
    }

    [Fact]
    public async Task Batch_rejects_invalid_tree_names_and_idempotency_keys_and_writes_nothing()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using ServiceProvider provider = TestServices.Build(postgres.ConnectionString);
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        BatchExecutor executor = scope.ServiceProvider.GetRequiredService<BatchExecutor>();
        TestDb testDb = new(postgres.ConnectionString);
        string id = Guid.NewGuid().ToString("N");
        Actor actor = await CreateActorAsync(scope, $"owner-{id}", ct);

        string tooLong = id + new string('a', 257 - id.Length);
        string longest = id + new string('b', 256 - id.Length);
        foreach (string badName in new[] { "", "   ", tooLong, $"nul-\0-{id}", $"bell-\u0007-{id}" })
        {
            await AssertRejectedAsync(executor, actor, new BatchRequest(null, [new CreateTreeOperation(null, badName)]), "invalid_name", ct);
            await AssertRejectedAsync(
                executor,
                actor,
                new BatchRequest(null, [new CreateTreeOperation("t", $"kept-{id}"), new RenameTreeOperation(null, new RecordRef(null, "t"), badName)]),
                "invalid_name",
                ct);
        }

        Assert.Equal(0, await testDb.CountTreesNamedAsync(tooLong, ct));
        Assert.Equal(0, await testDb.CountTreesNamedAsync($"kept-{id}", ct));

        await executor.ExecuteAsync(actor, new BatchRequest(null, [new CreateTreeOperation(null, longest)]), ct);
        Assert.Equal(1, await testDb.CountTreesNamedAsync(longest, ct));

        foreach (string badKey in new[] { new string('k', 513), $"nul-\0-{id}" })
        {
            await AssertRejectedAsync(
                executor,
                actor,
                new BatchRequest(null, [new CreateTreeOperation(null, $"keyed-{id}")], badKey),
                "invalid_idempotency_key",
                ct);
        }

        Assert.Equal(0, await testDb.CountTreesNamedAsync($"keyed-{id}", ct));

        string longestKey = id + new string('k', 512 - id.Length);
        await executor.ExecuteAsync(actor, new BatchRequest(null, [new CreateTreeOperation(null, $"keyed-{id}")], longestKey), ct);
        Assert.Equal(1, await testDb.CountTreesNamedAsync($"keyed-{id}", ct));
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
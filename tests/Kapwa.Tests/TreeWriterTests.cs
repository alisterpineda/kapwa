using System.Data.Common;

using Kapwa.Core;
using Kapwa.Core.Services;
using Kapwa.Core.Writes;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Kapwa.Tests;

public class TreeWriterTests(PostgresFixture postgres)
{
    [Fact]
    public async Task A_run_that_fails_saves_nothing_and_a_run_that_writes_nothing_has_no_batch()
    {
        TestDatabase database = await postgres.CreateMigratedDatabaseAsync();
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using ServiceProvider provider = TestServices.Build(database.ConnectionString);
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        TreeWriter writer = scope.ServiceProvider.GetRequiredService<TreeWriter>();
        TreeWrites writes = scope.ServiceProvider.GetRequiredService<TreeWrites>();
        Actor actor = await TestActors.CreateAsync(scope.ServiceProvider, $"owner-{Guid.NewGuid():N}", ct);

        InvalidOperationException thrown = await Assert.ThrowsAsync<InvalidOperationException>(() => writer.RunAsync(
            actor,
            async ct =>
            {
                await writes.CreateRepositoryAsync("Lost archive", null, null, ct);
                throw new InvalidOperationException("The run failed.");
            },
            ct));
        Assert.Equal("The run failed.", thrown.Message);

        await using (KapwaDbContext read = database.CreateDbContext())
        {
            Assert.False(await read.Repositories.IgnoreQueryFilters().AnyAsync(ct));
            Assert.False(await read.AuditEntries.AnyAsync(ct));
        }

        Assert.Null(await writer.RunAsync(actor, _ => Task.CompletedTask, ct));
    }

    [Fact]
    public async Task A_run_answers_what_its_work_returned_with_its_batch()
    {
        TestDatabase database = await postgres.CreateMigratedDatabaseAsync();
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using ServiceProvider provider = TestServices.Build(database.ConnectionString);
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        TreeWriter writer = scope.ServiceProvider.GetRequiredService<TreeWriter>();
        TreeWrites writes = scope.ServiceProvider.GetRequiredService<TreeWrites>();
        Actor actor = await TestActors.CreateAsync(scope.ServiceProvider, $"owner-{Guid.NewGuid():N}", ct);

        (Guid? batchId, Guid repositoryId) = await writer.RunAsync(actor, ct => writes.CreateRepositoryAsync("Kept archive", null, null, ct), ct);

        await using KapwaDbContext read = database.CreateDbContext();
        Assert.Equal("Kept archive", (await read.Repositories.SingleAsync(r => r.Id == repositoryId, ct)).Name);
        Assert.NotNull(batchId);
        Assert.Equal(batchId, (await read.AuditEntries.SingleAsync(a => a.RecordId == repositoryId, ct)).BatchId);
    }

    [Fact]
    public async Task A_write_method_called_outside_a_run_is_refused()
    {
        TestDatabase database = await postgres.CreateMigratedDatabaseAsync();
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using ServiceProvider provider = TestServices.Build(database.ConnectionString);
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        TreeWrites writes = scope.ServiceProvider.GetRequiredService<TreeWrites>();

        await Assert.ThrowsAsync<InvalidOperationException>(() => writes.CreateRepositoryAsync("Lost archive", null, null, ct));

        await using KapwaDbContext read = database.CreateDbContext();
        Assert.False(await read.Repositories.IgnoreQueryFilters().AnyAsync(ct));
    }

    [Fact]
    public async Task A_rejected_run_writes_nothing_and_leaves_nothing_for_a_later_save()
    {
        TestDatabase database = await postgres.CreateMigratedDatabaseAsync();
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using ServiceProvider provider = TestServices.Build(database.ConnectionString);
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        TestDb testDb = new(database.ConnectionString);
        string id = Guid.NewGuid().ToString("N");
        Actor actor = await TestActors.CreateAsync(scope.ServiceProvider, $"owner-{id}", ct);

        // A write that names a record which does not exist is rejected, and the source made before it is not kept.
        await WriteAssert.RejectedAsync(
            scope.ServiceProvider,
            actor,
            async (writes, ct) =>
            {
                await writes.CreateSourceAsync($"f-{id}", null, null, null, ct);
                await writes.UpdateSourceAsync(Guid.CreateVersion7(), $"f-renamed-{id}", null, null, null, ct);
            },
            "record_not_found",
            ct);

        // A later run on the same context saves only its own writes.
        await TestWrites.RunAsync(scope.ServiceProvider, actor, (writes, ct) => writes.CreateSourceAsync($"g-{id}", null, null, null, ct), ct);
        Assert.Equal(0, await testDb.CountSourcesTitledAsync($"f-{id}", ct));
        Assert.Equal(0, await testDb.CountSourcesTitledAsync($"f-renamed-{id}", ct));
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
        KapwaDbContext db = scope.ServiceProvider.GetRequiredService<KapwaDbContext>();
        TestDb testDb = new(database.ConnectionString);
        string id = Guid.NewGuid().ToString("N");
        UserService users = scope.ServiceProvider.GetRequiredService<UserService>();
        await users.CreateAsync($"owner-{id}", ct);
        Actor actor = await TestActors.ForUserAsync(scope.ServiceProvider, $"owner-{id}", ct);

        await WriteAssert.RejectedAsync(
            scope.ServiceProvider,
            actor,
            async (writes, ct) =>
            {
                await writes.CreateSourceAsync($"lost-{id}", null, null, null, ct);
                await writes.UpdateSourceAsync(Guid.CreateVersion7(), $"renamed-{id}", null, null, null, ct);
            },
            "record_not_found",
            ct);

        Assert.Empty(db.ChangeTracker.Entries());
        await db.SaveChangesAsync(ct);
        Assert.Equal(0, await testDb.CountSourcesTitledAsync($"lost-{id}", ct));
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
}

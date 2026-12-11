using Kapwa.Core;
using Kapwa.Core.Batches;
using Kapwa.Core.Writes;

using Microsoft.EntityFrameworkCore;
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
        BatchExecutor executor = scope.ServiceProvider.GetRequiredService<BatchExecutor>();
        Actor actor = await TestActors.CreateAsync(scope.ServiceProvider, $"owner-{Guid.NewGuid():N}", ct);

        InvalidOperationException thrown = await Assert.ThrowsAsync<InvalidOperationException>(() => writer.RunAsync(
            actor,
            async ct =>
            {
                await executor.ExecuteAsync(actor, new BatchRequest([new CreateRepositoryOperation(null, "Lost archive")]), ct);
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
}

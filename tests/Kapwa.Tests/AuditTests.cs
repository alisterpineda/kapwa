using Kapwa.Core;
using Kapwa.Core.Batches;
using Kapwa.Core.Model;
using Kapwa.Core.Services;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Kapwa.Tests;

public class AuditTests(PostgresFixture postgres)
{
    [Fact]
    public async Task Each_operation_bumps_the_row_version_and_appends_one_audit_row()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        DateTimeOffset t1 = new(2030, 1, 2, 3, 4, 5, TimeSpan.Zero);
        DateTimeOffset t2 = t1.AddHours(1);
        TestClock clock = new() { UtcNow = t1 };
        await using ServiceProvider provider = TestServices.Build(postgres.ConnectionString, s => s.AddSingleton<TimeProvider>(clock));
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        BatchExecutor executor = scope.ServiceProvider.GetRequiredService<BatchExecutor>();
        string id = Guid.NewGuid().ToString("N");

        UserService users = scope.ServiceProvider.GetRequiredService<UserService>();
        await users.CreateAsync($"user-{id}", ct);
        Actor actor = await TestActors.ReadWriteAsync(scope.ServiceProvider, $"user-{id}", ct, "audit-client");

        BatchResult first = await executor.ExecuteAsync(
            actor,
            new BatchRequest(null, [new CreateTreeOperation("t", $"A-{id}"), new RenameTreeOperation(null, new RecordRef(null, "t"), $"B-{id}")]),
            ct);
        Assert.Equal([1, 2], first.Results.Select(r => r.Version));

        clock.UtcNow = t2;
        BatchResult second = await executor.ExecuteAsync(
            actor,
            new BatchRequest(first.TreeId, [new RenameTreeOperation(null, new RecordRef(first.TreeId, null), $"C-{id}")]),
            ct);
        Assert.Equal([3], second.Results.Select(r => r.Version));

        await using KapwaDbContext read = postgres.CreateDbContext();
        read.CurrentTreeId = first.TreeId;
        Tree tree = await read.Trees.SingleAsync(ct);
        Assert.Equal(3, tree.Version);
        Assert.Equal(t1, tree.CreatedAt);

        List<AuditEntry> rows = await read.AuditEntries.OrderBy(a => a.VersionAfter).ToListAsync(ct);
        Assert.Equal([1, 2, 3], rows.Select(r => r.VersionAfter));
        Assert.Equal([AuditOperationType.Create, AuditOperationType.Update, AuditOperationType.Update], rows.Select(r => r.OperationType));
        Assert.Equal(first.BatchId, rows[0].BatchId);
        Assert.Equal(first.BatchId, rows[1].BatchId);
        Assert.Equal(second.BatchId, rows[2].BatchId);
        Assert.NotEqual(first.BatchId, second.BatchId);
        Assert.Equal([t1, t1, t2], rows.Select(r => r.Timestamp));
        Assert.All(rows, r =>
        {
            Assert.Equal(actor.UserId, r.ActorUserId);
            Assert.Equal(actor.ClientId, r.ClientId);
            Assert.Equal(actor.ClientName, r.ClientName);
            Assert.Equal(first.TreeId, r.TreeId);
            Assert.Equal("tree", r.RecordType);
            Assert.Equal(first.TreeId, r.RecordId);
        });

        Assert.Null(rows[0].Before);
        Assert.Equal($"A-{id}", Name(rows[0].After));
        Assert.Equal($"A-{id}", Name(rows[1].Before));
        Assert.Equal($"B-{id}", Name(rows[1].After));
        Assert.Equal($"B-{id}", Name(rows[2].Before));
        Assert.Equal($"C-{id}", Name(rows[2].After));

        rows[0].RecordType = "changed";
        await Assert.ThrowsAsync<InvalidOperationException>(() => read.SaveChangesAsync(ct));

        await using KapwaDbContext unscoped = postgres.CreateDbContext();
        Assert.Empty(await unscoped.AuditEntries.Where(a => a.TreeId == first.TreeId).ToListAsync(ct));
    }

    private static string Name(string? json) =>
        System.Text.Json.JsonDocument.Parse(json!).RootElement.GetProperty("name").GetString()!;
}
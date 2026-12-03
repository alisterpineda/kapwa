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
        TestDatabase database = await postgres.CreateMigratedDatabaseAsync();
        CancellationToken ct = TestContext.Current.CancellationToken;
        DateTimeOffset t1 = new(2030, 1, 2, 3, 4, 5, TimeSpan.Zero);
        DateTimeOffset t2 = t1.AddHours(1);
        TestClock clock = new() { UtcNow = t1 };
        await using ServiceProvider provider = TestServices.Build(database.ConnectionString, s => s.AddSingleton<TimeProvider>(clock));
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        BatchExecutor executor = scope.ServiceProvider.GetRequiredService<BatchExecutor>();
        string id = Guid.NewGuid().ToString("N");

        UserService users = scope.ServiceProvider.GetRequiredService<UserService>();
        await users.CreateAsync($"user-{id}", ct);
        Actor actor = await TestActors.ReadWriteAsync(scope.ServiceProvider, $"user-{id}", ct, "audit-client");

        BatchResult first = await executor.ExecuteAsync(
            actor,
            new BatchRequest([new CreateSourceOperation("s", $"A-{id}"), new UpdateSourceOperation(null, new RecordRef(null, "s"), $"B-{id}")]),
            ct);
        Assert.Equal([1, 2], first.Results.Select(r => r.Version));
        Guid sourceId = first.Results[0].RecordId;

        clock.UtcNow = t2;
        BatchResult second = await executor.ExecuteAsync(
            actor,
            new BatchRequest([new UpdateSourceOperation(null, new RecordRef(sourceId, null), $"C-{id}")]),
            ct);
        Assert.Equal([3], second.Results.Select(r => r.Version));

        await using KapwaDbContext read = database.CreateDbContext();
        Source source = await read.Sources.SingleAsync(ct);
        Assert.Equal(3, source.Version);
        Assert.Equal(t1, source.CreatedAt);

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
            Assert.Equal("source", r.RecordType);
            Assert.Equal(sourceId, r.RecordId);
        });

        Assert.Null(rows[0].Before);
        Assert.Equal($"A-{id}", Title(rows[0].After));
        Assert.Equal($"A-{id}", Title(rows[1].Before));
        Assert.Equal($"B-{id}", Title(rows[1].After));
        Assert.Equal($"B-{id}", Title(rows[2].Before));
        Assert.Equal($"C-{id}", Title(rows[2].After));

        rows[0].RecordType = "changed";
        await Assert.ThrowsAsync<InvalidOperationException>(() => read.SaveChangesAsync(ct));
    }

    [Fact]
    public async Task An_audit_row_has_no_tree_column()
    {
        TestDatabase database = await postgres.CreateMigratedDatabaseAsync();
        CancellationToken ct = TestContext.Current.CancellationToken;
        TestDb db = new(database.ConnectionString);

        Assert.Equal(
            0,
            await db.CountAsync(
                """SELECT count(*) FROM information_schema.columns WHERE table_name = 'AuditEntries' AND column_name = 'TreeId'""", ct));
        Assert.True(
            await db.CountAsync("""SELECT count(*) FROM information_schema.columns WHERE table_name = 'AuditEntries'""", ct) > 0);
    }

    private static string Title(string? json) =>
        System.Text.Json.JsonDocument.Parse(json!).RootElement.GetProperty("title").GetString()!;
}
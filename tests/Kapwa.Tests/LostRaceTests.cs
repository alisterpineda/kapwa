using System.Data.Common;

using Kapwa.Core;
using Kapwa.Core.Batches;
using Kapwa.Core.Model;
using Kapwa.Core.Reads;
using Kapwa.Core.Services;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Kapwa.Tests;

public class LostRaceTests(PostgresFixture postgres)
{
    [Fact]
    public async Task A_write_that_loses_a_race_to_a_unique_index_gets_the_code_of_the_duplicate_it_ran_into()
    {
        TestDatabase database = await postgres.CreateMigratedDatabaseAsync();
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using ServiceProvider provider = TestServices.Build(database.ConnectionString);
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        BatchExecutor executor = scope.ServiceProvider.GetRequiredService<BatchExecutor>();
        UserService users = scope.ServiceProvider.GetRequiredService<UserService>();
        TestDb testDb = new(database.ConnectionString);
        string id = Guid.NewGuid().ToString("N");
        await users.CreateAsync($"owner-{id}", ct);
        Actor actor = await TestActors.ForUserAsync(scope.ServiceProvider, $"owner-{id}", ct);

        static RecordRef Ref(string name) => new(null, name);
        static RecordRef Id(Guid value) => new(value, null);

        BatchResult made = await executor.ExecuteAsync(
            actor,
            new BatchRequest(
                [
                    new CreateSourceOperation("s", $"Register {id}"),
                    new CreateCitationOperation("cit", Ref("s"), "no. 1"),
                    new CreatePersonOperation("ana", "female", "unknown"),
                    new CreateFactOperation("fact", "birth", null, null, null),
                    new CreateFactParticipantOperation(null, Ref("fact"), Ref("ana"), "child", null),
                    new CreatePlaceOperation("place", "Maribojoc", null),
                ]),
            ct);
        Guid Made(string name) => made.Results.Single(r => r.Ref == name).RecordId;
        Guid sourceId = Made("s");
        Guid ana = Made("ana");
        Guid place = Made("place");

        // Another transaction holds the same row uncommitted: the batch's own duplicate check cannot see it, so its
        // insert waits on the unique index and fails once that transaction commits.
        async Task LosesAsync(TreeRecord winner, string table, BatchOperation operation, string code)
        {
            await using KapwaDbContext other = database.CreateDbContext();
            await using IDbContextTransaction held = await other.Database.BeginTransactionAsync(ct);
            winner.CreatedAt = DateTimeOffset.UtcNow;
            other.Add(winner);
            await other.SaveChangesAsync(ct);

            Task<BatchResult> losing = executor.ExecuteAsync(actor, new BatchRequest([operation]), ct);
            await WaitsOnUniqueIndexAsync(testDb, table, losing, ct);

            await held.CommitAsync(ct);
            BatchRejectedException ex = await Assert.ThrowsAsync<BatchRejectedException>(() => losing);
            Assert.Equal(code, ex.Code);
        }

        await LosesAsync(
            new ExternalId { RecordType = "person", RecordId = ana, System = "familysearch", Value = "PJJW-YBJ" },
            "ExternalIds",
            new CreateExternalIdOperation(null, "person", Id(ana), "familysearch", "PJJW-YBJ"),
            "external_id_exists");
        await LosesAsync(
            new Repository { Name = "Diocesan archive" },
            "Repositories",
            new CreateRepositoryOperation(null, "Diocesan archive"),
            "repository_exists");
        BatchResult repositoryMade = await executor.ExecuteAsync(
            actor, new BatchRequest([new CreateRepositoryOperation(null, "Parish archive")]), ct);
        Guid parish = repositoryMade.Results[0].RecordId;
        await LosesAsync(
            new Holding { SourceId = sourceId, RepositoryId = parish },
            "Holdings",
            new CreateHoldingOperation(null, Id(sourceId), Id(parish)),
            "holding_exists");
        BatchResult copyHoldingMade = await executor.ExecuteAsync(
            actor,
            new BatchRequest(
                [
                    new CreateRepositoryOperation("r", "Chancery archive"),
                    new CreateHoldingOperation("h", Id(sourceId), Ref("r")),
                ]),
            ct);
        Guid chancery = copyHoldingMade.Results[1].RecordId;
        await LosesAsync(
            new CitationHolding { CitationId = Made("cit"), HoldingId = chancery },
            "CitationHoldings",
            new CreateCitationHoldingOperation(null, Id(Made("cit")), Id(chancery), null, null),
            "citation_holding_exists");
        await LosesAsync(
            new CitationLink { CitationId = Made("cit"), Position = 0, FactId = Made("fact") },
            "CitationLinks",
            new CreateCitationLinkOperation(null, Id(Made("cit")), 0, Id(Made("fact")), null, false),
            "already_cited");

        await LosesAsync(
            new PlaceName { PlaceId = place, Name = "Malabojoc", SearchText = TextNormalizer.Normalize("Malabojoc") },
            "PlaceNames",
            new CreatePlaceNameOperation(null, Id(place), "Malabojoc", 0),
            "duplicate_place_name");

        await using KapwaDbContext read = database.CreateDbContext();
        Assert.Equal(1, await read.Citations.CountAsync(ct));
        Assert.Equal(1, await read.ExternalIds.CountAsync(ct));
        Assert.Equal(3, await read.Repositories.CountAsync(ct));
        Assert.Equal(2, await read.Holdings.CountAsync(ct));
        Assert.Equal(1, await read.CitationHoldings.CountAsync(ct));
        Assert.Equal(1, await read.CitationLinks.CountAsync(ct));
        // The refused writes left no audit rows: only the setup batches are recorded.
        Assert.Equal(0, await read.AuditEntries.CountAsync(a => a.BatchId != made.BatchId && a.BatchId != repositoryMade.BatchId && a.BatchId != copyHoldingMade.BatchId, ct));
    }

    [Fact]
    public async Task A_retry_that_loses_the_race_to_its_own_first_attempt_gets_that_attempt_s_response()
    {
        TestDatabase database = await postgres.CreateMigratedDatabaseAsync();
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using ServiceProvider provider = TestServices.Build(database.ConnectionString);
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        BatchExecutor executor = scope.ServiceProvider.GetRequiredService<BatchExecutor>();
        UserService users = scope.ServiceProvider.GetRequiredService<UserService>();
        TestDb testDb = new(database.ConnectionString);
        string id = Guid.NewGuid().ToString("N");
        await users.CreateAsync($"owner-{id}", ct);
        Actor actor = await TestActors.ForUserAsync(scope.ServiceProvider, $"owner-{id}", ct);

        // The first attempt runs on a context whose commit waits at a gate, so the retry starts while it is still in
        // flight and waits on the unique index named by the table.
        async Task RetryReplaysAsync(BatchRequest request, string table)
        {
            HeldCommit gate = new();
            await using ServiceProvider slow = TestServices.Build(
                database.ConnectionString,
                services => services.AddDbContext<KapwaDbContext>(options => options.UseNpgsql(database.ConnectionString).AddInterceptors(gate)));
            await using AsyncServiceScope slowScope = slow.CreateAsyncScope();
            BatchExecutor slowExecutor = slowScope.ServiceProvider.GetRequiredService<BatchExecutor>();

            Task<BatchResult> first = slowExecutor.ExecuteAsync(actor, request, ct);
            await gate.Reached.Task.WaitAsync(TimeSpan.FromSeconds(10), ct);
            Task<BatchResult> retry = executor.ExecuteAsync(actor, request, ct);
            await WaitsOnUniqueIndexAsync(testDb, table, retry, ct);
            gate.Release.SetResult();

            BatchResult original = await first;
            BatchResult replayed = await retry;
            Assert.Equal(original.BatchId, replayed.BatchId);
            Assert.Equal(original.Results[0].RecordId, replayed.Results[0].RecordId);
        }

        // The retry's repository runs into the first attempt's.
        await RetryReplaysAsync(
            new BatchRequest([new CreateRepositoryOperation(null, $"Archive {id}")], $"repository-{id}"),
            "Repositories");

        // A person collides with nothing, so the retry only runs into the first attempt's record of the key itself.
        await RetryReplaysAsync(
            new BatchRequest([new CreatePersonOperation(null, "female", "unknown")], $"person-{id}"),
            "IdempotencyRecords");

        await using KapwaDbContext read = database.CreateDbContext();
        Assert.Equal(1, await read.Repositories.CountAsync(ct));
        Assert.Equal(1, await read.Persons.CountAsync(ct));
    }

    [Fact]
    public async Task A_holding_upload_that_loses_a_race_to_the_same_bytes_answers_with_the_file_stored_first()
    {
        TestDatabase database = await postgres.CreateMigratedDatabaseAsync();
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using ServiceProvider provider = TestServices.Build(database.ConnectionString);
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        BatchExecutor executor = scope.ServiceProvider.GetRequiredService<BatchExecutor>();
        MediaService media = scope.ServiceProvider.GetRequiredService<MediaService>();
        UserService users = scope.ServiceProvider.GetRequiredService<UserService>();
        TestDb testDb = new(database.ConnectionString);
        string id = Guid.NewGuid().ToString("N");
        await users.CreateAsync($"owner-{id}", ct);
        Actor actor = await TestActors.ForUserAsync(scope.ServiceProvider, $"owner-{id}", ct);

        BatchResult made = await executor.ExecuteAsync(
            actor,
            new BatchRequest(
                [
                    new CreateSourceOperation("s", $"Register {id}"),
                    new CreateRepositoryOperation("r", $"Archive {id}"),
                    new CreateHoldingOperation("h", new RecordRef(null, "s"), new RecordRef(null, "r")),
                ]),
            ct);
        Guid holdingId = made.Results.Single(r => r.Ref == "h").RecordId;
        byte[] bytes = "%PDF-1.7 register"u8.ToArray();

        // Another upload of the same bytes holds its row uncommitted, so this upload's own duplicate checks cannot see it.
        await using KapwaDbContext other = database.CreateDbContext();
        await using IDbContextTransaction held = await other.Database.BeginTransactionAsync(ct);
        MediaItem winner = new()
        {
            HoldingId = holdingId,
            ContentType = "application/pdf",
            ByteSize = bytes.Length,
            Sha256 = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(bytes)),
            FileName = "register.pdf",
            CreatedAt = DateTimeOffset.UtcNow,
        };
        other.Add(winner);
        await other.SaveChangesAsync(ct);

        Task<MediaResult> losing = media.AttachToHoldingAsync(actor, holdingId, new MemoryStream(bytes), "register.pdf", null, ct);
        await WaitsOnUniqueIndexAsync(testDb, "Media", losing, ct);
        await held.CommitAsync(ct);

        MediaResult result = await losing;
        Assert.False(result.Created);
        Assert.Equal(winner.Id, result.MediaId);
        await using KapwaDbContext read = database.CreateDbContext();
        Assert.Equal(1, await read.Media.CountAsync(m => m.HoldingId == holdingId, ct));
    }

    private static async Task WaitsOnUniqueIndexAsync(TestDb testDb, string table, Task write, CancellationToken ct)
    {
        string waiting = $"""
            SELECT count(*) FROM pg_stat_activity
            WHERE wait_event_type = 'Lock' AND wait_event = 'transactionid' AND query LIKE '%INSERT INTO "{table}"%'
            """;
        for (int attempt = 0; await testDb.CountAsync(waiting, ct) == 0; attempt++)
        {
            Assert.False(write.IsCompleted, $"The {table} write finished without waiting on the unique index.");
            Assert.True(attempt < 200, $"The {table} write never waited on the unique index.");
            await Task.Delay(50, ct);
        }
    }

    private sealed class HeldCommit : DbTransactionInterceptor
    {
        public TaskCompletionSource Reached { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override async ValueTask<InterceptionResult> TransactionCommittingAsync(
            DbTransaction transaction,
            TransactionEventData eventData,
            InterceptionResult result,
            CancellationToken cancellationToken = default)
        {
            Reached.TrySetResult();
            await Release.Task.WaitAsync(cancellationToken);
            return result;
        }
    }
}
using Kapwa.Core;
using Kapwa.Core.Batches;
using Kapwa.Core.Model;
using Kapwa.Core.Services;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Kapwa.Tests;

public class EvidenceBatchTests(PostgresFixture postgres)
{
    [Fact]
    public async Task Source_and_citation_operations_write_versioned_audited_rows_and_refuse_a_duplicate_citation()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using ServiceProvider provider = TestServices.Build(postgres.ConnectionString);
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        BatchExecutor executor = scope.ServiceProvider.GetRequiredService<BatchExecutor>();
        string id = Guid.NewGuid().ToString("N");
        (Actor actor, Guid treeId) = await NewTreeAsync(scope, id, ct);

        BatchResult first = await executor.ExecuteAsync(
            actor,
            new BatchRequest(
                treeId,
                [
                    new CreateSourceOperation("s", $"Register {id}", null, """{"parish":"X"}"""),
                    new CreateCitationOperation(null, new RecordRef(null, "s"), null, "84", null, "461", "F", "113", null, null, null, null),
                ]),
            ct);

        Assert.Equal(["source", "citation"], first.Results.Select(r => r.RecordType));
        Assert.All(first.Results, r => Assert.Equal(1, r.Version));

        Guid sourceId = first.Results[0].RecordId;
        await using (KapwaDbContext read = postgres.CreateDbContext())
        {
            read.CurrentTreeId = treeId;
            Source source = await read.Sources.SingleAsync(ct);
            Citation citation = await read.Citations.SingleAsync(ct);
            Assert.Equal(1, source.Version);
            Assert.Equal(1, citation.Version);
            Assert.Equal(sourceId, citation.SourceId);

            List<AuditEntry> audit = await read.AuditEntries.Where(a => a.BatchId == first.BatchId).OrderBy(a => a.Sequence).ToListAsync(ct);
            Assert.Equal([0, 1], audit.Select(a => a.Sequence));
            Assert.All(audit, a =>
            {
                Assert.Equal(AuditOperationType.Create, a.OperationType);
                Assert.Null(a.Before);
            });
            Assert.Contains($"Register {id}", audit[0].After);
            Assert.Contains("461", audit[1].After);
        }

        BatchOperation Citation(string entry, string? film = "F", string? image = "113", RecordRef? source = null) =>
            new CreateCitationOperation(null, source ?? new RecordRef(sourceId, null), null, null, null, entry, film, image, null, null, null, null);

        await AssertRejectedAsync(executor, actor, treeId, [Citation("461")], "citation_exists", ct);

        BatchResult other = await executor.ExecuteAsync(actor, new BatchRequest(treeId, [Citation("462")]), ct);
        Assert.Equal("citation", other.Results[0].RecordType);

        await AssertRejectedAsync(executor, actor, treeId, [Citation("464", film: null)], "natural_key_required", ct);
        await AssertRejectedAsync(executor, actor, treeId, [Citation("465", source: new RecordRef(Guid.NewGuid(), null))], "record_not_found", ct);

        CreateCitationOperation named = new("c", new RecordRef(sourceId, null), null, null, null, "463", "F", "113", null, null, null, null);
        await AssertRejectedAsync(executor, actor, treeId, [named, Citation("466", source: new RecordRef(null, "c"))], "invalid_ref", ct);

        await AssertRejectedAsync(executor, actor, treeId, [new CreateSourceOperation(null, "Bad fields", null, "[1]")], "invalid_fields", ct);
        await AssertRejectedAsync(executor, actor, treeId, [new CreateSourceOperation(null, "Lone surrogate", null, """{"note":"\ud800"}""")], "invalid_fields", ct);
        await AssertRejectedAsync(executor, actor, treeId, [new CreateSourceOperation(null, "Bad\0title", null, null)], "invalid_text", ct);
        await AssertRejectedAsync(executor, actor, treeId, [new CreateSourceOperation("a\0b", "Fine title", null, null)], "invalid_text", ct);

        string queued = $"Q-{id}";
        await AssertRejectedAsync(
            executor,
            actor,
            treeId,
            [new CreateSourceOperation(null, queued, null, null), Citation("467", source: new RecordRef(Guid.NewGuid(), null))],
            "record_not_found",
            ct);

        await using (KapwaDbContext read = postgres.CreateDbContext())
        {
            read.CurrentTreeId = treeId;
            Assert.Equal(0, await read.Sources.CountAsync(s => s.Title == queued, ct));
            Assert.Equal(2, await read.Citations.CountAsync(ct));
        }

        UserService users = scope.ServiceProvider.GetRequiredService<UserService>();
        await users.CreateAsync($"stranger-{id}", ct);
        Actor stranger = await TestActors.ReadWriteAsync(scope.ServiceProvider, $"stranger-{id}", ct);
        await AssertRejectedAsync(executor, stranger, treeId, [new CreateSourceOperation(null, "Theirs", null, null)], "tree_not_found", ct);
    }

    [Fact]
    public async Task Claims_and_their_participants_are_written_in_one_batch_and_terms_outside_the_vocabulary_are_refused()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using ServiceProvider provider = TestServices.Build(postgres.ConnectionString);
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        BatchExecutor executor = scope.ServiceProvider.GetRequiredService<BatchExecutor>();
        string id = Guid.NewGuid().ToString("N");
        (Actor actor, Guid treeId) = await NewTreeAsync(scope, id, ct);

        BatchResult result = await executor.ExecuteAsync(
            actor,
            new BatchRequest(
                treeId,
                [
                    new CreateSourceOperation("s", $"Register {id}", null, null),
                    new CreateCitationOperation("cit", new RecordRef(null, "s"), null, null, null, "1", "F", "1", null, null, null, null),
                    new CreateRecordPersonOperation("a", new RecordRef(null, "cit"), 0, "Ana"),
                    new CreateRecordPersonOperation("b", new RecordRef(null, "cit"), 1, null),
                    new CreateClaimOperation("c", new RecordRef(null, "cit"), 0, "baptism", null, "catorce de Octubre", null, null, "primary"),
                    new CreateClaimParticipantOperation(null, new RecordRef(null, "c"), new RecordRef(null, "a"), "child", null, true),
                    new CreateClaimParticipantOperation(null, new RecordRef(null, "c"), new RecordRef(null, "b"), "godparent", "padrino", false),
                ]),
            ct);

        Assert.Equal(7, result.Results.Count);
        Assert.All(result.Results, r => Assert.Equal(1, r.Version));
        Guid a = result.Results[2].RecordId;
        Guid b = result.Results[3].RecordId;

        await using (KapwaDbContext read = postgres.CreateDbContext())
        {
            read.CurrentTreeId = treeId;
            Claim claim = await read.Claims.SingleAsync(ct);
            Assert.Equal("baptism", claim.Type);
            Assert.Equal("primary", claim.Quality);
            Assert.Equal("catorce de Octubre", claim.DateAsWritten);
            List<ClaimParticipant> participants = await read.ClaimParticipants.OrderBy(p => p.Role).ToListAsync(ct);
            Assert.Equal([a, b], participants.Select(p => p.RecordPersonId));
            Assert.Equal(["child", "godparent"], participants.Select(p => p.Role));
            Assert.Equal([true, false], participants.Select(p => p.IsPrincipal));
            Assert.Null((await read.RecordPersons.SingleAsync(p => p.Id == b, ct)).NameAsWritten);
            Assert.Equal(7, await read.AuditEntries.CountAsync(e => e.BatchId == result.BatchId, ct));
        }

        async Task RefuseAsync(Func<string, BatchOperation[]> tail, string code)
        {
            string title = $"Unique-{Guid.NewGuid():N}";
            BatchOperation[] operations =
            [
                new CreateSourceOperation("s", title, null, null),
                new CreateCitationOperation("cit", new RecordRef(null, "s"), null, null, null, "1", "F", "1", null, null, null, null),
                new CreateRecordPersonOperation("a", new RecordRef(null, "cit"), 0, "Ana"),
                .. tail(title),
            ];
            await AssertRejectedAsync(executor, actor, treeId, operations, code, ct);
            await using KapwaDbContext read = postgres.CreateDbContext();
            read.CurrentTreeId = treeId;
            Assert.Equal(0, await read.Sources.CountAsync(s => s.Title == title, ct));
        }

        CreateClaimOperation Claim(string type = "baptism", string quality = "primary") =>
            new("c", new RecordRef(null, "cit"), 0, type, null, null, null, null, quality);

        await RefuseAsync(_ => [Claim(type: "christening")], "unknown_type");
        await RefuseAsync(
            _ => [Claim(), new CreateClaimParticipantOperation(null, new RecordRef(null, "c"), new RecordRef(null, "a"), "sponsor", null, true)],
            "unknown_role");
        await RefuseAsync(_ => [Claim(quality: "hearsay")], "invalid_value");
        await RefuseAsync(
            _ => [Claim(), new CreateClaimParticipantOperation(null, new RecordRef(null, "c"), new RecordRef(null, "c"), "child", null, true)],
            "invalid_ref");
    }

    private async Task<(Actor Actor, Guid TreeId)> NewTreeAsync(AsyncServiceScope scope, string id, CancellationToken ct)
    {
        UserService users = scope.ServiceProvider.GetRequiredService<UserService>();
        await users.CreateAsync($"owner-{id}", ct);
        Actor actor = await TestActors.ReadWriteAsync(scope.ServiceProvider, $"owner-{id}", ct);
        TreeService trees = scope.ServiceProvider.GetRequiredService<TreeService>();
        BatchResult tree = await trees.CreateAsync(actor, $"tree-{id}", null, ct);
        return (actor, tree.TreeId);
    }

    private static async Task AssertRejectedAsync(BatchExecutor executor, Actor actor, Guid treeId, IReadOnlyList<BatchOperation> operations, string code, CancellationToken ct)
    {
        BatchRejectedException ex = await Assert.ThrowsAsync<BatchRejectedException>(
            () => executor.ExecuteAsync(actor, new BatchRequest(treeId, operations), ct));
        Assert.Equal(code, ex.Code);
    }
}
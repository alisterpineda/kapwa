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
                    new CreateSourceOperation("s", $"Register {id}", "parish_register", """{"parish":"X"}"""),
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

        await BatchAssert.RejectedAsync(executor, actor, treeId, [Citation("461")], "citation_exists", ct);

        BatchResult other = await executor.ExecuteAsync(actor, new BatchRequest(treeId, [Citation("462")]), ct);
        Assert.Equal("citation", other.Results[0].RecordType);

        await BatchAssert.RejectedAsync(executor, actor, treeId, [Citation("464", film: null)], "natural_key_required", ct);
        await BatchAssert.RejectedAsync(executor, actor, treeId, [Citation("465", source: new RecordRef(Guid.NewGuid(), null))], "record_not_found", ct);

        CreateCitationOperation named = new("c", new RecordRef(sourceId, null), null, null, null, "463", "F", "113", null, null, null, null);
        await BatchAssert.RejectedAsync(executor, actor, treeId, [named, Citation("466", source: new RecordRef(null, "c"))], "invalid_ref", ct);

        await BatchAssert.RejectedAsync(executor, actor, treeId, [new CreateSourceOperation(null, "Bad fields", null, "[1]")], "invalid_fields", ct);
        await BatchAssert.RejectedAsync(executor, actor, treeId, [new CreateSourceOperation(null, "Lone surrogate", null, """{"note":"\ud800"}""")], "invalid_fields", ct);
        await BatchAssert.RejectedAsync(executor, actor, treeId, [new CreateSourceOperation(null, "Bad\0title", null, null)], "invalid_text", ct);
        await BatchAssert.RejectedAsync(executor, actor, treeId, [new CreateSourceOperation("a\0b", "Fine title", null, null)], "invalid_text", ct);

        string queued = $"Q-{id}";
        await BatchAssert.RejectedAsync(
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
        await BatchAssert.RejectedAsync(executor, stranger, treeId, [new CreateSourceOperation(null, "Theirs", null, null)], "tree_not_found", ct);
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
            await BatchAssert.RejectedAsync(executor, actor, treeId, operations, code, ct);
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

    [Fact]
    public async Task Update_operations_raise_the_version_and_audit_the_values_before_and_after()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using ServiceProvider provider = TestServices.Build(postgres.ConnectionString);
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        BatchExecutor executor = scope.ServiceProvider.GetRequiredService<BatchExecutor>();
        string id = Guid.NewGuid().ToString("N");
        (Actor actor, Guid treeId) = await NewTreeAsync(scope, id, ct);

        static RecordRef Ref(string name) => new(null, name);
        static RecordRef Id(Guid value) => new(value, null);

        BatchResult created = await executor.ExecuteAsync(
            actor,
            new BatchRequest(
                treeId,
                [
                    new CreateSourceOperation("s", $"Register {id}", null, null),
                    new CreateCitationOperation("c1", Ref("s"), null, "84", null, "1", "F", "1", null, null, null, null),
                    new CreateCitationOperation("c2", Ref("s"), null, null, null, "2", "F", "1", null, null, null, null),
                    new CreateRecordPersonOperation("kid", Ref("c1"), 0, "Ana"),
                    new CreateClaimOperation("claim", Ref("c1"), 0, "baptism", "old value", null, null, null, "primary", "1917"),
                    new CreateClaimParticipantOperation("part", Ref("claim"), Ref("kid"), "child", null, true),
                    new CreateClaimOperation("used", Ref("c1"), 1, "baptism", "used value", null, null, null, "primary"),
                    new CreateClaimParticipantOperation("usedPart", Ref("used"), Ref("kid"), "child", null, true),
                ]),
            ct);
        Guid Made(string name) => created.Results.Single(r => r.Ref == name).RecordId;
        Guid sourceId = Made("s");
        Guid citationId = Made("c1");
        Guid secondCitationId = Made("c2");
        Guid kidId = Made("kid");
        Guid claimId = Made("claim");
        Guid participantId = Made("part");
        Guid usedId = Made("used");
        Guid usedParticipantId = Made("usedPart");

        string newTitle = $"Registro Nuevo Ñandú {id}";
        BatchResult updated = await executor.ExecuteAsync(
            actor,
            new BatchRequest(
                treeId,
                [
                    new UpdateSourceOperation(null, Id(sourceId), newTitle, null, null),
                    new UpdateCitationOperation(null, Id(citationId), null, "85", null, "1", "F", "1", null, null, null, null),
                    new UpdateRecordPersonOperation(null, Id(kidId), "Ana Maria"),
                    new UpdateClaimOperation(null, Id(claimId), "baptism", "old value", null, null, null, "primary", "abt 1918"),
                    new UpdateClaimParticipantOperation(null, Id(participantId), Id(kidId), "child", "hijo", true),
                ]),
            ct);

        Guid[] updatedIds = [sourceId, citationId, kidId, claimId, participantId];
        Assert.Equal(updatedIds, updated.Results.Select(r => r.RecordId));
        Assert.All(updated.Results, r => Assert.Equal(2, r.Version));

        await using (KapwaDbContext read = postgres.CreateDbContext())
        {
            read.CurrentTreeId = treeId;
            Source source = await read.Sources.SingleAsync(ct);
            Assert.Equal((2, newTitle, TextNormalizer.Normalize(newTitle)), (source.Version, source.Title, source.SearchText));
            Assert.Equal((2, "85"), ((await read.Citations.SingleAsync(c => c.Id == citationId, ct)) is { } c ? (c.Version, c.Folio) : default));
            Assert.Equal((2, "Ana Maria"), ((await read.RecordPersons.SingleAsync(ct)) is { } p ? (p.Version, p.NameAsWritten) : default));
            Claim claim = await read.Claims.SingleAsync(c => c.Id == claimId, ct);
            Assert.Equal((2, "abt 1918", new DateOnly(1918, 1, 1), Vocabulary.About), (claim.Version, claim.Date, claim.SortDate, claim.DateQualifier));
            ClaimParticipant participant = await read.ClaimParticipants.SingleAsync(p => p.Id == participantId, ct);
            Assert.Equal((2, "hijo"), (participant.Version, participant.RoleAsWritten));

            List<AuditEntry> audit = await read.AuditEntries.Where(a => a.BatchId == updated.BatchId).OrderBy(a => a.Sequence).ToListAsync(ct);
            Assert.Equal(updatedIds, audit.Select(a => a.RecordId));
            Assert.Equal(["source", "citation", "record_person", "claim", "claim_participant"], audit.Select(a => a.RecordType));
            Assert.All(audit, a =>
            {
                Assert.Equal(AuditOperationType.Update, a.OperationType);
                Assert.Equal(2, a.VersionAfter);
            });

            Assert.Contains($"Register {id}", audit[0].Before);
            Assert.Contains("Ñandú", audit[0].After);
            Assert.Contains("\"84\"", audit[1].Before);
            Assert.Contains("\"85\"", audit[1].After);
            Assert.Contains("\"Ana\"", audit[2].Before);
            Assert.Contains("Ana Maria", audit[2].After);
            Assert.Contains("1917", audit[3].Before);
            Assert.Contains("abt 1918", audit[3].After);
            Assert.Contains("1918-01-01", audit[3].After);
            Assert.Contains("about", audit[3].After);
            Assert.DoesNotContain("hijo", audit[4].Before);
            Assert.Contains("hijo", audit[4].After);
        }

        // A claim with a live support link keeps its type and its participants' record-person, role and principal flag.
        BatchResult conclusions = await executor.ExecuteAsync(
            actor,
            new BatchRequest(
                treeId,
                [
                    new CreatePersonOperation("ana", "female", "unknown"),
                    new CreateFactOperation("fact", "baptism", null, null, null),
                    new CreateFactParticipantOperation(null, Ref("fact"), Ref("ana"), "child", null, true),
                    new CreateIdentityLinkOperation(null, Id(kidId), Ref("ana"), "high", null),
                    new CreateSupportLinkOperation(null, Id(usedId), "fact", Ref("fact"), "supports", null),
                ]),
            ct);
        Assert.Equal("support_link", conclusions.Results[^1].RecordType);

        Task Refuse(string code, params BatchOperation[] operations) =>
            BatchAssert.RejectedAsync(executor, actor, treeId, operations, code, ct);

        await Refuse("claim_in_use", new UpdateClaimOperation(null, Id(usedId), "birth", "used value", null, null, null, "primary"));
        await Refuse("claim_in_use", new UpdateClaimParticipantOperation(null, Id(usedParticipantId), Id(kidId), "parent", null, true));
        await Refuse("claim_in_use", new UpdateClaimParticipantOperation(null, Id(usedParticipantId), Id(kidId), "child", null, false));
        await Refuse("invalid_date", new UpdateClaimOperation(null, Id(claimId), "baptism", "old value", null, null, null, "primary", "someday"));

        BatchResult value = await executor.ExecuteAsync(
            actor,
            new BatchRequest(treeId, [new UpdateClaimOperation(null, Id(usedId), "baptism", "changed value", null, null, null, "secondary")]),
            ct);
        Assert.Equal(2, Assert.Single(value.Results).Version);

        // An update whose values equal the row's is still applied.
        BatchResult same = await executor.ExecuteAsync(
            actor,
            new BatchRequest(treeId, [new UpdateRecordPersonOperation(null, Id(kidId), "Ana Maria")]),
            ct);
        Assert.Equal(3, Assert.Single(same.Results).Version);

        await Refuse("citation_exists", new UpdateCitationOperation(null, Id(secondCitationId), null, null, null, "1", "F", "1", null, null, null, null));

        await using KapwaDbContext after = postgres.CreateDbContext();
        after.CurrentTreeId = treeId;
        Assert.Equal(2, (await after.Claims.SingleAsync(c => c.Id == usedId, ct)).Version);
        Assert.Equal("baptism", (await after.Claims.SingleAsync(c => c.Id == usedId, ct)).Type);
        Assert.Equal(1, (await after.ClaimParticipants.SingleAsync(p => p.Id == usedParticipantId, ct)).Version);
        Assert.Equal(1, (await after.Citations.SingleAsync(c => c.Id == secondCitationId, ct)).Version);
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
}
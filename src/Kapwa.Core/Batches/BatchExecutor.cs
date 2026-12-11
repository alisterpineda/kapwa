using System.Text.Json;

using Kapwa.Core.Model;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

using Npgsql;

namespace Kapwa.Core.Batches;

public partial class BatchExecutor(KapwaDbContext db, TimeProvider clock)
{
    public const int MaxOperations = 200;

    public Task<BatchResult> ExecuteAsync(Actor actor, BatchRequest request, CancellationToken ct = default) =>
        RunAsync(actor, request, true, ct);

    // For a batch the server builds itself, such as a place merge, whose size follows the data; only the cap on operations is skipped.
    internal Task<BatchResult> ExecuteUncappedAsync(Actor actor, BatchRequest request, CancellationToken ct = default) =>
        RunAsync(actor, request, false, ct);

    private async Task<BatchResult> RunAsync(Actor actor, BatchRequest request, bool capOperations, CancellationToken ct)
    {
        Validate(request, capOperations);

        string? requestHash = request.IdempotencyKey is null ? null : HashRequest(request);
        Guid batchId = Guid.CreateVersion7();

        await using IDbContextTransaction transaction = await db.Database.BeginTransactionAsync(ct);
        try
        {
            if (await ReplayAsync(actor, request.IdempotencyKey, requestHash, ct) is { } replay)
            {
                return replay;
            }

            // Two moves at once could each pass the check for a loop and together make one, so batches that move a place
            // run one at a time. The lock is taken before any write, so no batch waits for it while holding a row.
            if (request.Operations.Any(o => o is UpdatePlaceOperation { ParentPlace: not null } or MovePlaceOperation))
            {
                await RecordLocks.LockPlaceMovesAsync(db, ct);
            }

            // A place is deleted after a check that no fact, child place or name points at it, so batches that delete one, or that
            // point a fact, a child place or a name at a place, run one at a time and a fact cannot land on a place being deleted.
            if (request.Operations.Any(o => o is DeleteRecordOperation { RecordType: PlaceRecordType }
                or CreateFactOperation { Place: not null } or UpdateFactOperation { Place: not null }
                or CreatePlaceOperation { ParentPlace: not null } or UpdatePlaceOperation { ParentPlace: not null }
                or CreatePlaceNameOperation or MoveFactPlaceOperation or MovePlaceOperation or MovePlaceNameOperation or MergePlaceOperation))
            {
                await RecordLocks.LockPlaceUsesAsync(db, ct);
            }

            // A holding is written after a check that its pair is free, a copy after a check that its holding is the citation's source's, media
            // on a live copy, and a repository, holding or copy is deleted after a check that nothing names it, so batches that do any of these
            // run one at a time, and each sees the holdings, copies and media the one before it left.
            if (request.Operations.Any(o => o is CreateHoldingOperation or CreateCitationHoldingOperation or CreateMediaOperation or CreateHoldingMediaOperation or DeleteRecordOperation { RecordType: RepositoryRecordType or HoldingRecordType or CitationHoldingRecordType }))
            {
                await RecordLocks.LockHoldingsAsync(db, ct);
            }

            BatchState state = new();
            List<OperationResult> results = new(request.Operations.Count);
            for (int sequence = 0; sequence < request.Operations.Count; sequence++)
            {
                BatchOperation operation = request.Operations[sequence];
                // Each group of operations hands the types it does not know to the next: evidence, conclusions, links.
                Applied applied = await ApplyEvidenceAsync(operation, state, ct);

                if (operation.Ref is not null)
                {
                    state.Created[operation.Ref] = (applied.RecordType, applied.RecordId);
                }

                db.AuditEntries.Add(new AuditEntry
                {
                    ActorUserId = actor.UserId,
                    ClientId = actor.ClientId,
                    Timestamp = clock.GetUtcNow(),
                    OperationType = applied.Type,
                    BatchId = batchId,
                    Sequence = sequence,
                    RecordType = applied.RecordType,
                    RecordId = applied.RecordId,
                    VersionAfter = applied.VersionAfter,
                    Before = applied.Before,
                    After = applied.After,
                });
                results.Add(new OperationResult(operation.Ref, applied.RecordType, applied.RecordId, applied.VersionAfter));

                // Saved inside the transaction so a later operation's checks can query this one's rows.
                await db.SaveChangesAsync(ct);
            }

            await CheckNamesKeptAsync(state, ct);

            BatchResult result = new(batchId, results);
            if (request.IdempotencyKey is not null)
            {
                db.IdempotencyRecords.Add(new IdempotencyRecord
                {
                    UserId = actor.UserId,
                    ClientId = actor.ClientId,
                    Key = request.IdempotencyKey,
                    RequestHash = requestHash!,
                    Response = JsonSerializer.Serialize(result),
                    CreatedAt = clock.GetUtcNow(),
                });
            }

            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            return result;
        }
        catch (Exception ex)
        {
            db.ChangeTracker.Clear();
            bool rolledBack = false;
            try
            {
                await transaction.RollbackAsync(CancellationToken.None);
                rolledBack = true;
            }
            catch (Exception)
            {
                // The failure that ended the batch is the one to report; disposing the transaction discards it.
            }

            if (UniqueIndexHit(ex) is { } index)
            {
                // The winner may be this request's own first attempt, committed while this retry waited: that is a replay.
                if (rolledBack && await ReplayAsync(actor, request.IdempotencyKey, requestHash, ct) is { } replayed)
                {
                    return replayed;
                }

                if (LostRace(index) is { } rejection)
                {
                    throw rejection;
                }
            }

            throw;
        }
    }

    // The response stored for an idempotency key, when the key was already used with a request of this hash.
    private async Task<BatchResult?> ReplayAsync(Actor actor, string? idempotencyKey, string? requestHash, CancellationToken ct)
    {
        if (idempotencyKey is null)
        {
            return null;
        }

        IdempotencyRecord? existing = await db.IdempotencyRecords.AsNoTracking().SingleOrDefaultAsync(
            r => r.UserId == actor.UserId && r.ClientId == actor.ClientId && r.Key == idempotencyKey,
            ct);
        if (existing is null)
        {
            return null;
        }

        if (existing.RequestHash != requestHash)
        {
            throw new BatchRejectedException("idempotency_conflict", "The idempotency key was already used with a different request.");
        }

        return JsonSerializer.Deserialize<BatchResult>(existing.Response)!;
    }

    // A write whose own duplicate check passed can still lose to a concurrent batch: the unique index then stops it,
    // and it gets the refusal that check would have raised. The names are the ones the migrations give the indexes.
    private static BatchRejectedException? LostRace(string index) =>
        index switch
        {
            "IX_ExternalIds_System_Value" => ExternalIdExists(),
            "IX_Media_CitationHoldingId_Sha256" => MediaExists(),
            "IX_Media_HoldingId_Sha256" => MediaExists(),
            "IX_Repositories_Name" => RepositoryExists(),
            "IX_PlaceNames_PlaceId_SearchText" => DuplicatePlaceName(),
            "IX_Holdings_SourceId_RepositoryId" => HoldingExists(),
            "IX_CitationHoldings_CitationId_HoldingId" => CitationHoldingExists(),
            "IX_CitationLinks_CitationId_FactId" => FactAlreadyCited(),
            "IX_CitationLinks_CitationId_RelationshipId" => RelationshipAlreadyCited(),
            _ => null,
        };

    // The unique index that stopped a save, when that is why it failed. Any such index can mean a concurrent attempt
    // of the same request won, the index on idempotency keys included.
    private static string? UniqueIndexHit(Exception failure) =>
        failure is DbUpdateException { InnerException: PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } violation }
            ? violation.ConstraintName
            : null;

    // A request that carries a fingerprint is identified by it alone: its operations may depend on what was read
    // before it was built, so a replay would build different ones.
    private static string HashRequest(BatchRequest request) =>
        request.Fingerprint is { } fingerprint
            ? Sha256Hex.Of(fingerprint)
            : Sha256Hex.Of(JsonSerializer.Serialize(new RequestBody(request.Operations)));

    // The stored response of an earlier request with this key and fingerprint, asked for before the caller reads
    // anything to build its operations. Null when there is no key or no stored response.
    public async Task<BatchResult?> FindReplayAsync(Actor actor, string? idempotencyKey, string fingerprint, CancellationToken ct = default)
    {
        CheckIdempotencyKey(idempotencyKey);
        return await ReplayAsync(actor, idempotencyKey, Sha256Hex.Of(fingerprint), ct);
    }

    private static void CheckIdempotencyKey(string? key)
    {
        if (key is not null && (key.Length > IdempotencyRecord.KeyMaxLength || key.Any(char.IsControl)))
        {
            throw new BatchRejectedException(
                "invalid_idempotency_key",
                $"An idempotency key holds at most {IdempotencyRecord.KeyMaxLength} characters and no control characters.");
        }
    }

    // Refuses more operations than a batch from a client may hold. A service that runs a batch uncapped checks what its client sent with it.
    internal static void CheckOperationCount(int count)
    {
        if (count > MaxOperations)
        {
            throw new BatchRejectedException("too_many_operations", $"A batch holds at most {MaxOperations} operations.");
        }
    }

    private static void Validate(BatchRequest request, bool capOperations)
    {
        if (request.Operations.Count == 0)
        {
            throw new BatchRejectedException("empty_batch", "A batch needs at least one operation.");
        }

        if (capOperations)
        {
            CheckOperationCount(request.Operations.Count);
        }

        CheckIdempotencyKey(request.IdempotencyKey);

        HashSet<string> seen = new(StringComparer.Ordinal);
        for (int i = 0; i < request.Operations.Count; i++)
        {
            BatchOperation operation = request.Operations[i];
            if (operation.Ref is not null)
            {
                CheckText(operation.Ref, TextLimits.Short);
            }

            ValidateEvidence(operation);
            ValidateConclusions(operation);
            ValidateLinks(operation);

            foreach (RecordRef reference in operation.References)
            {
                if ((reference.Id is null) == (reference.Ref is null))
                {
                    throw new BatchRejectedException("invalid_ref", "A record reference needs exactly one of an ID and a ref.");
                }

                if (reference.Ref is not null && !seen.Contains(reference.Ref))
                {
                    throw new BatchRejectedException("unknown_ref", $"The ref {reference.Ref} does not name an earlier operation.");
                }
            }

            if (operation.Ref is not null && !seen.Add(operation.Ref))
            {
                throw new BatchRejectedException("duplicate_ref", $"The ref {operation.Ref} is used more than once.");
            }
        }
    }
}

internal sealed record Applied(AuditOperationType Type, string RecordType, Guid RecordId, int VersionAfter, string? Before, string After);

internal sealed class BatchState
{
    public Dictionary<string, (string RecordType, Guid Id)> Created { get; } = new(StringComparer.Ordinal);

    // The persons a name of whom the batch removed, checked at its end for a name left.
    public HashSet<Guid> PersonsWhoLostAName { get; } = [];
}

internal sealed record RequestBody(IReadOnlyList<BatchOperation> Operations);
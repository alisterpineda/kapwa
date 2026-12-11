using System.Text.Json;

using Kapwa.Core.Model;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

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

        Guid batchId = Guid.CreateVersion7();

        await using IDbContextTransaction transaction = await db.Database.BeginTransactionAsync(ct);
        try
        {
            // Taken before any read or write, so the batch's checks read the rows the batch before it left.
            await RecordLocks.LockTreeWritesAsync(db, ct);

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
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            return result;
        }
        catch (Exception)
        {
            db.ChangeTracker.Clear();
            try
            {
                await transaction.RollbackAsync(CancellationToken.None);
            }
            catch (Exception)
            {
                // The failure that ended the batch is the one to report; disposing the transaction discards it.
            }

            throw;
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

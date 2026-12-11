using Kapwa.Core.Model;

using Kapwa.Core.Writes;

namespace Kapwa.Core.Batches;

public partial class BatchExecutor(KapwaDbContext db, TimeProvider clock, TreeWriter writer, WriteRun run)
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

        BatchState state = new();
        List<OperationResult> results = new(request.Operations.Count);
        Guid? batchId = await writer.RunAsync(
            actor,
            async ct =>
            {
                foreach (BatchOperation operation in request.Operations)
                {
                    // Each group of operations hands the types it does not know to the next: evidence, conclusions, links.
                    Applied applied = await ApplyEvidenceAsync(operation, state, ct);

                    if (operation.Ref is not null)
                    {
                        state.Created[operation.Ref] = (applied.RecordType, applied.RecordId);
                    }


                    // Saved inside the transaction so a later operation's checks can query this one's rows; the save
                    // writes the operation's audit row and raises the row's version.
                    await db.SaveChangesAsync(ct);
                    results.Add(new OperationResult(operation.Ref, applied.RecordType, applied.RecordId, applied.Row.Version));
                }
            },
            ct);

        // A batch holds at least one operation, and every operation writes a row.
        return new BatchResult(batchId ?? throw new InvalidOperationException("The batch wrote nothing."), results);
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

// The row an operation created or changed, which the operation reports once it is saved.
internal sealed record Applied(TreeRecord Row)
{
    public string RecordType => RecordTypes.For(Row.GetType());

    public Guid RecordId => Row.Id;
}

internal sealed class BatchState
{
    public Dictionary<string, (string RecordType, Guid Id)> Created { get; } = new(StringComparer.Ordinal);
}

using System.Text.Json;

using Kapwa.Core.Model;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Kapwa.Core.Batches;

public partial class BatchExecutor(KapwaDbContext db, TimeProvider clock)
{
    public const int MaxOperations = 200;

    private const string TreeRecordType = "tree";

    public async Task<BatchResult> ExecuteAsync(Actor actor, BatchRequest request, CancellationToken ct = default)
    {
        RequireWrite(actor);
        Validate(request);

        string? requestHash = request.IdempotencyKey is null ? null : HashRequest(request);
        Guid batchId = Guid.CreateVersion7();
        Guid treeId = request.TreeId ?? Guid.CreateVersion7();
        db.CurrentTreeId = treeId;

        await using IDbContextTransaction transaction = await db.Database.BeginTransactionAsync(ct);
        try
        {
            if (request.IdempotencyKey is not null)
            {
                IdempotencyRecord? existing = await db.IdempotencyRecords.SingleOrDefaultAsync(
                    r => r.UserId == actor.UserId && r.ClientId == actor.ClientId && r.Key == request.IdempotencyKey,
                    ct);
                if (existing is not null)
                {
                    if (existing.RequestHash != requestHash)
                    {
                        throw new BatchRejectedException("idempotency_conflict", "The idempotency key was already used with a different request.");
                    }

                    return JsonSerializer.Deserialize<BatchResult>(existing.Response)!;
                }
            }

            Tree? tree = null;
            if (request.TreeId is not null)
            {
                tree = await db.Trees.SingleOrDefaultAsync(t => t.Id == treeId, ct);
                if (tree is null || tree.OwnerUserId != actor.UserId)
                {
                    throw new BatchRejectedException("tree_not_found", "The tree does not exist.");
                }
            }

            BatchState state = new(treeId, tree);
            List<OperationResult> results = new(request.Operations.Count);
            for (int sequence = 0; sequence < request.Operations.Count; sequence++)
            {
                BatchOperation operation = request.Operations[sequence];
                Applied applied = operation switch
                {
                    CreateTreeOperation create => ApplyCreateTree(actor, create, state),
                    RenameTreeOperation rename => ApplyRenameTree(rename, state),
                    // Each group of operations hands the types it does not know to the next: evidence, conclusions, links.
                    _ => await ApplyEvidenceAsync(operation, state, ct),
                };

                if (operation.Ref is not null)
                {
                    state.Created[operation.Ref] = (applied.RecordType, applied.RecordId);
                }

                db.AuditEntries.Add(new AuditEntry
                {
                    TreeId = treeId,
                    ActorUserId = actor.UserId,
                    ClientId = actor.ClientId,
                    ClientName = actor.ClientName,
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

            BatchResult result = new(batchId, treeId, results);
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
        catch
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

    internal static void RequireWrite(Actor actor)
    {
        if (actor.Scope != TokenScope.ReadWrite)
        {
            throw new BatchRejectedException("forbidden_scope", "The access token is read-only and cannot write.");
        }
    }

    private static string HashRequest(BatchRequest request) =>
        Sha256Hex.Of(JsonSerializer.Serialize(new RequestBody(request.TreeId, request.Operations)));

    private static string TreeValues(Tree tree) => JsonSerializer.Serialize(new { name = tree.Name });

    private Applied ApplyCreateTree(Actor actor, CreateTreeOperation create, BatchState state)
    {
        Tree tree = new()
        {
            Id = state.TreeId,
            Name = create.Name,
            OwnerUserId = actor.UserId,
            CreatedAt = clock.GetUtcNow(),
        };
        db.Trees.Add(tree);
        state.Tree = tree;
        return new Applied(AuditOperationType.Create, TreeRecordType, tree.Id, tree.Version, null, TreeValues(tree));
    }

    private static Applied ApplyRenameTree(RenameTreeOperation rename, BatchState state)
    {
        Guid targetId = rename.Tree.Id
            ?? (rename.Tree.Ref is not null && state.Created.TryGetValue(rename.Tree.Ref, out (string RecordType, Guid Id) made)
                ? made.Id
                : throw new BatchRejectedException("unknown_ref", $"The ref {rename.Tree.Ref} does not name an earlier operation."));
        if (targetId != state.TreeId || state.Tree is not { } tree)
        {
            throw new BatchRejectedException("tree_mismatch", "The operation targets a tree other than the one the batch is bound to.");
        }

        string before = TreeValues(tree);
        tree.Name = rename.Name;
        tree.Version++;
        return new Applied(AuditOperationType.Update, TreeRecordType, tree.Id, tree.Version, before, TreeValues(tree));
    }

    private static bool IsValidTreeName(string? name) =>
        !string.IsNullOrWhiteSpace(name) && name.Length <= Tree.NameMaxLength && !name.Any(char.IsControl);

    private static void Validate(BatchRequest request)
    {
        if (request.Operations.Count == 0)
        {
            throw new BatchRejectedException("empty_batch", "A batch needs at least one operation.");
        }

        if (request.Operations.Count > MaxOperations)
        {
            throw new BatchRejectedException("too_many_operations", $"A batch holds at most {MaxOperations} operations.");
        }

        if (request.TreeId is null && request.Operations[0] is not CreateTreeOperation)
        {
            throw new BatchRejectedException("tree_required", "A batch needs a tree, or must start by creating one.");
        }

        if (request.IdempotencyKey is { } key && (key.Length > IdempotencyRecord.KeyMaxLength || key.Any(char.IsControl)))
        {
            throw new BatchRejectedException(
                "invalid_idempotency_key",
                $"An idempotency key holds at most {IdempotencyRecord.KeyMaxLength} characters and no control characters.");
        }

        HashSet<string> seen = new(StringComparer.Ordinal);
        for (int i = 0; i < request.Operations.Count; i++)
        {
            BatchOperation operation = request.Operations[i];
            if (operation.Ref is not null)
            {
                CheckText(operation.Ref, TextLimits.Short);
            }

            if (operation is CreateTreeOperation && (request.TreeId is not null || i != 0))
            {
                throw new BatchRejectedException("tree_mismatch", "Create-tree is allowed only as the first operation of a batch with no tree.");
            }

            ValidateEvidence(operation);
            ValidateConclusions(operation);
            ValidateLinks(operation);

            bool invalidName = operation switch
            {
                CreateTreeOperation create => !IsValidTreeName(create.Name),
                RenameTreeOperation rename => !IsValidTreeName(rename.Name),
                _ => false,
            };
            if (invalidName)
            {
                throw new BatchRejectedException(
                    "invalid_name",
                    $"A tree name must not be blank, and holds at most {Tree.NameMaxLength} characters and no control characters.");
            }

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

internal sealed class BatchState(Guid treeId, Tree? tree)
{
    public Guid TreeId { get; } = treeId;

    public Tree? Tree { get; set; } = tree;

    public Dictionary<string, (string RecordType, Guid Id)> Created { get; } = new(StringComparer.Ordinal);
}

internal sealed record RequestBody(Guid? TreeId, IReadOnlyList<BatchOperation> Operations);
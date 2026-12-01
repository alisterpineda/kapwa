using System.Text.Json;

using Kapwa.Core.Model;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Kapwa.Core.Batches;

public class BatchExecutor(KapwaDbContext db, TimeProvider clock)
{
    public const int MaxOperations = 200;

    private const string TreeRecordType = "tree";

    public async Task<BatchResult> ExecuteAsync(Actor actor, BatchRequest request, CancellationToken ct = default)
    {
        if (actor.Scope != TokenScope.ReadWrite)
        {
            throw new BatchRejectedException("forbidden_scope", "The access token is read-only and cannot write.");
        }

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

            Dictionary<string, Guid> created = new(StringComparer.Ordinal);
            List<OperationResult> results = new(request.Operations.Count);
            for (int sequence = 0; sequence < request.Operations.Count; sequence++)
            {
                BatchOperation operation = request.Operations[sequence];
                string? before = null;
                AuditOperationType operationType;
                switch (operation)
                {
                    case CreateTreeOperation create:
                        tree = new Tree
                        {
                            Id = treeId,
                            Name = create.Name,
                            OwnerUserId = actor.UserId,
                            CreatedAt = clock.GetUtcNow(),
                        };
                        db.Trees.Add(tree);
                        operationType = AuditOperationType.Create;
                        break;
                    case RenameTreeOperation rename:
                        Guid targetId = Resolve(rename.Tree, created);
                        if (targetId != treeId || tree is null)
                        {
                            throw new BatchRejectedException("tree_mismatch", "The operation targets a tree other than the one the batch is bound to.");
                        }

                        before = TreeValues(tree);
                        tree.Name = rename.Name;
                        tree.Version++;
                        operationType = AuditOperationType.Update;
                        break;
                    default:
                        throw new BatchRejectedException("unknown_operation", "The operation type is not supported.");
                }

                if (operation.Ref is not null)
                {
                    created[operation.Ref] = treeId;
                }

                db.AuditEntries.Add(new AuditEntry
                {
                    TreeId = treeId,
                    ActorUserId = actor.UserId,
                    ClientId = actor.ClientId,
                    ClientName = actor.ClientName,
                    Timestamp = clock.GetUtcNow(),
                    OperationType = operationType,
                    BatchId = batchId,
                    Sequence = sequence,
                    RecordType = TreeRecordType,
                    RecordId = treeId,
                    VersionAfter = tree.Version,
                    Before = before,
                    After = TreeValues(tree),
                });
                results.Add(new OperationResult(operation.Ref, TreeRecordType, treeId, tree.Version));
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

    private static string HashRequest(BatchRequest request) =>
        Sha256Hex.Of(JsonSerializer.Serialize(new RequestBody(request.TreeId, request.Operations)));

    private static string TreeValues(Tree tree) => JsonSerializer.Serialize(new { name = tree.Name });

    private static Guid Resolve(RecordRef record, Dictionary<string, Guid> created) =>
        record.Id
        ?? (record.Ref is not null && created.TryGetValue(record.Ref, out Guid id)
            ? id
            : throw new BatchRejectedException("unknown_ref", $"The ref {record.Ref} does not name an earlier operation."));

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
            if (operation is CreateTreeOperation && (request.TreeId is not null || i != 0))
            {
                throw new BatchRejectedException("tree_mismatch", "Create-tree is allowed only as the first operation of a batch with no tree.");
            }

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

internal sealed record RequestBody(Guid? TreeId, IReadOnlyList<BatchOperation> Operations);
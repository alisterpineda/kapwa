using System.Text.Json;

using Kapwa.Core.Batches;
using Kapwa.Core.Links;
using Kapwa.Core.Model;
using Kapwa.Core.Reads;

using Microsoft.EntityFrameworkCore;

namespace Kapwa.Core.Services;

public class LinkService(KapwaDbContext db, TreeService trees, BatchExecutor executor)
{
    public async Task<LinkEntryNamesResult> LinkEntryNamesAsync(Actor actor, Guid treeId, IReadOnlyList<NewEntryNameLink> links, string? idempotencyKey, CancellationToken ct)
    {
        BatchExecutor.RequireWrite(actor);

        if (links is null || links.Count == 0)
        {
            throw new BatchRejectedException("empty_batch", "A batch needs at least one operation.");
        }

        if (links.Contains(null!))
        {
            throw new BatchRejectedException("invalid_value", "A link must not be null.");
        }

        await trees.RequireAsync(actor, treeId, ct);

        string fingerprint = JsonSerializer.Serialize(new { treeId, links });
        LinkEntryNamesResult Result(Guid? batchId) => new(batchId, links.Select(l => l.EntryNameId).ToList());
        if (await executor.FindReplayAsync(actor, idempotencyKey, fingerprint, ct) is { } stored)
        {
            return Result(stored.BatchId);
        }

        // A link to the person the name is already linked to is skipped, whether the link stood before this call
        // or is an earlier entry of it; a link to another person is refused.
        List<Guid> ids = links.Select(l => l.EntryNameId).Distinct().ToList();
        Dictionary<Guid, Guid?> standing = await db.EntryNames
            .Where(n => ids.Contains(n.Id))
            .ToDictionaryAsync(n => n.Id, n => n.PersonId, ct);
        Dictionary<Guid, Guid> requested = [];
        List<BatchOperation> operations = [];
        foreach (NewEntryNameLink link in links)
        {
            if (requested.TryGetValue(link.EntryNameId, out Guid earlier))
            {
                if (earlier != link.PersonId)
                {
                    throw new BatchRejectedException("already_linked", "The call links one entry name to two different persons.");
                }
            }
            else if (standing.TryGetValue(link.EntryNameId, out Guid? existing) && existing is not null)
            {
                if (existing != link.PersonId)
                {
                    throw new BatchRejectedException("already_linked", "The entry name is already linked to another person.");
                }
            }
            else
            {
                requested[link.EntryNameId] = link.PersonId;
                operations.Add(new LinkEntryNameOperation(null, new RecordRef(link.EntryNameId, null), new RecordRef(link.PersonId, null)));
            }
        }

        Guid? batchId = null;
        if (operations.Count > 0)
        {
            batchId = (await executor.ExecuteAsync(actor, new BatchRequest(treeId, operations, idempotencyKey, fingerprint), ct)).BatchId;
        }

        return Result(batchId);
    }
}
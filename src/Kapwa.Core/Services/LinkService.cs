using System.Text.Json;

using Kapwa.Core.Batches;
using Kapwa.Core.Links;
using Kapwa.Core.Model;
using Kapwa.Core.Reads;

using Microsoft.EntityFrameworkCore;

namespace Kapwa.Core.Services;

public class LinkService(KapwaDbContext db, TreeService trees, BatchExecutor executor)
{
    public async Task<LinkRecordPersonsResult> LinkRecordPersonsAsync(Actor actor, Guid treeId, IReadOnlyList<NewIdentityLink> links, string? idempotencyKey, CancellationToken ct)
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
        if (await executor.FindReplayAsync(actor, idempotencyKey, fingerprint, ct) is { } stored)
        {
            return await ResultAsync(stored.BatchId, links, ct);
        }

        // A link to the person the record-person already stands for is skipped, whether the link stood before this call
        // or is an earlier entry of it; a link to another person is refused.
        Dictionary<Guid, IdentityLink> standing = await AssertedLinksAsync(links, ct);
        Dictionary<Guid, Guid> requested = [];
        List<BatchOperation> operations = [];
        foreach (NewIdentityLink link in links)
        {
            if (requested.TryGetValue(link.RecordPersonId, out Guid earlier))
            {
                if (earlier != link.PersonId)
                {
                    throw new BatchRejectedException("already_linked", "The call links one record-person to two different persons.");
                }
            }
            else if (!standing.TryGetValue(link.RecordPersonId, out IdentityLink? existing))
            {
                requested[link.RecordPersonId] = link.PersonId;
                operations.Add(new CreateIdentityLinkOperation(
                    null, new RecordRef(link.RecordPersonId, null), new RecordRef(link.PersonId, null), link.Confidence, link.Reasoning));
            }
            else if (existing.PersonId != link.PersonId)
            {
                throw new BatchRejectedException("already_linked", "The record-person already has an asserted identity link to another person.");
            }
        }

        Guid? batchId = null;
        if (operations.Count > 0)
        {
            batchId = (await executor.ExecuteAsync(actor, new BatchRequest(treeId, operations, idempotencyKey, fingerprint), ct)).BatchId;
        }

        return await ResultAsync(batchId, links, ct);
    }

    private async Task<LinkRecordPersonsResult> ResultAsync(Guid? batchId, IReadOnlyList<NewIdentityLink> links, CancellationToken ct)
    {
        Dictionary<Guid, IdentityLink> standing = await AssertedLinksAsync(links, ct);
        return new LinkRecordPersonsResult(batchId, links.Select(l => standing[l.RecordPersonId].Id).ToList());
    }

    private Task<Dictionary<Guid, IdentityLink>> AssertedLinksAsync(IReadOnlyList<NewIdentityLink> links, CancellationToken ct) =>
        BatchExecutor.AssertedLinksAsync(db, links.Select(l => l.RecordPersonId).ToList(), ct);
}
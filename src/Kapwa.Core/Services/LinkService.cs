using Kapwa.Core.Batches;
using Kapwa.Core.Links;
using Kapwa.Core.Reads;

namespace Kapwa.Core.Services;

public class LinkService(BatchExecutor executor)
{
    public async Task<LinkRecordPersonsResult> LinkRecordPersonsAsync(Actor actor, Guid treeId, IReadOnlyList<NewIdentityLink> links, string? idempotencyKey, CancellationToken ct)
    {
        BatchExecutor.RequireWrite(actor);

        List<BatchOperation> operations = links
            .Select(link => (BatchOperation)new CreateIdentityLinkOperation(
                null, new RecordRef(link.RecordPersonId, null), new RecordRef(link.PersonId, null), link.Confidence, link.Reasoning))
            .ToList();

        BatchResult batch = await executor.ExecuteAsync(actor, new BatchRequest(treeId, operations, idempotencyKey), ct);
        return new LinkRecordPersonsResult(batch.BatchId, batch.Results.Select(r => r.RecordId).ToList());
    }
}
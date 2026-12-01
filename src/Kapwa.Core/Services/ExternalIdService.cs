using System.Text.Json;

using Kapwa.Core.Batches;
using Kapwa.Core.Conclusions;
using Kapwa.Core.ExternalIds;
using Kapwa.Core.Model;
using Kapwa.Core.Reads;

using Microsoft.EntityFrameworkCore;

namespace Kapwa.Core.Services;

public class ExternalIdService(KapwaDbContext db, TreeService trees, BatchExecutor executor, ConclusionService conclusions)
{
    public async Task<FindOrCreatePersonResult> FindOrCreatePersonAsync(
        Actor actor, Guid treeId, NewExternalId externalId, NewPerson person, string? idempotencyKey, CancellationToken ct)
    {
        BatchExecutor.RequireWrite(actor);
        await trees.RequireAsync(actor, treeId, ct);

        if (externalId is null || person is null)
        {
            throw new BatchRejectedException("invalid_value", "An external ID and a person are required.");
        }

        // The lookup below uses the external ID, so it is checked first as the batch would check it.
        BatchExecutor.CheckMember(externalId.System, Vocabulary.ExternalIdSystems, "invalid_value", "The external ID system");

        BatchExecutor.CheckRequiredText(externalId.Value, TextLimits.Short, "An external ID needs a value.");

        string fingerprint = JsonSerializer.Serialize(new { treeId, externalId, person });
        if (await executor.FindReplayAsync(actor, idempotencyKey, fingerprint, ct) is { } stored)
        {
            return Created(stored);
        }

        ExternalId? existing = await db.ExternalIds.AsNoTracking()
            .FirstOrDefaultAsync(e => e.System == externalId.System && e.Value == externalId.Value, ct);
        if (existing is not null)
        {
            return existing.RecordType == BatchExecutor.PersonRecordType
                ? new FindOrCreatePersonResult(null, existing.RecordId, false)
                : throw new BatchRejectedException("external_id_exists", "The external ID belongs to a record that is not a person.");
        }

        List<BatchOperation> operations = conclusions.PersonOperations(person);
        operations.Add(new CreateExternalIdOperation(null, BatchExecutor.PersonRecordType, new RecordRef(null, ConclusionService.MainRef), externalId.System, externalId.Value));

        BatchResult batch = await executor.ExecuteAsync(actor, new BatchRequest(treeId, operations, idempotencyKey, fingerprint), ct);
        return Created(batch);
    }

    private static FindOrCreatePersonResult Created(BatchResult batch) =>
        new(batch.BatchId, batch.Results.First(r => r.Ref == ConclusionService.MainRef).RecordId, true);
}
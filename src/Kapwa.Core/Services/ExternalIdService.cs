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
        BatchExecutor.CheckExternalId(externalId.System, externalId.Value);

        string fingerprint = JsonSerializer.Serialize(new { treeId, externalId, person });
        if (await executor.FindReplayAsync(actor, idempotencyKey, fingerprint, ct) is { } stored)
        {
            return Created(stored);
        }

        if (await FindPersonAsync(db, externalId, ct) is { } existingId)
        {
            return new FindOrCreatePersonResult(null, existingId, false);
        }

        List<BatchOperation> operations = conclusions.PersonOperations(person);
        operations.Add(new CreateExternalIdOperation(null, BatchExecutor.PersonRecordType, new RecordRef(null, ConclusionService.MainRef), externalId.System, externalId.Value));

        BatchResult batch = await executor.ExecuteAsync(actor, new BatchRequest(treeId, operations, idempotencyKey, fingerprint), ct);
        return Created(batch);
    }

    private static FindOrCreatePersonResult Created(BatchResult batch) =>
        new(batch.BatchId, batch.Results.First(r => r.Ref == ConclusionService.MainRef).RecordId, true);

    // The person that carries the external ID, or null when nothing carries it. Refused when another kind of record carries it.
    internal static async Task<Guid?> FindPersonAsync(KapwaDbContext db, NewExternalId externalId, CancellationToken ct)
    {
        ExternalId? existing = await db.ExternalIds.AsNoTracking()
            .FirstOrDefaultAsync(e => e.System == externalId.System && e.Value == externalId.Value, ct);
        if (existing is null)
        {
            return null;
        }

        return existing.RecordType == BatchExecutor.PersonRecordType
            ? existing.RecordId
            : throw new BatchRejectedException("external_id_exists", "The external ID belongs to a record that is not a person.");
    }
}
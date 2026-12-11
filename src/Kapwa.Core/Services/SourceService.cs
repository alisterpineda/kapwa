using Kapwa.Core.Batches;
using Kapwa.Core.Evidence;

using Microsoft.EntityFrameworkCore;

namespace Kapwa.Core.Services;

public class SourceService(BatchExecutor executor, KapwaDbContext db)
{
    private const string SourceRef = "source";

    // Makes a source on its own, with no citation, and returns its ID.
    public async Task<Guid> CreateAsync(Actor actor, NewSource source, CancellationToken ct)
    {
        RequireBody(source);
        List<BatchOperation> operations = [new CreateSourceOperation(SourceRef, source.Title, source.Notes, source.DateAsWritten, source.Date)];
        await HoldingOperations.AddAsync(db, new RecordRef(null, SourceRef), source.Holdings, false, operations, ct);
        BatchResult batch = await executor.ExecuteAsync(actor, new BatchRequest(operations, null), ct);
        return batch.Results.First(r => r.Ref == SourceRef).RecordId;
    }

    // Saves the source's title, date and notes, and, when the source gives holdings, makes its holdings match them.
    public async Task UpdateAsync(Actor actor, Guid sourceId, NewSource source, CancellationToken ct)
    {
        RequireBody(source);
        if (!await db.Sources.AsNoTracking().AnyAsync(s => s.Id == sourceId, ct))
        {
            throw new BatchRejectedException("record_not_found", "The source does not exist.");
        }

        RecordRef reference = new(sourceId, null);
        List<BatchOperation> operations = [new UpdateSourceOperation(null, reference, source.Title, source.Notes, source.DateAsWritten, source.Date)];
        await HoldingOperations.AddAsync(db, reference, source.Holdings, true, operations, ct);
        BatchExecutor.CheckOperationCount(source.Holdings?.Count ?? 0);

        // Removing a holding removes each of its files in the same batch, and a holding can have more than a batch's cap of them.
        await executor.ExecuteUncappedAsync(actor, new BatchRequest(operations, null), ct);
    }

    private static void RequireBody(NewSource? source)
    {
        if (source is null)
        {
            throw new BatchRejectedException("invalid_value", "Give the source.");
        }
    }
}
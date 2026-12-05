using Kapwa.Core.Batches;
using Kapwa.Core.Model;

using Microsoft.EntityFrameworkCore;

namespace Kapwa.Core.Services;

public class ConclusionEditService(BatchExecutor executor, KapwaDbContext db)
{
    public async Task UpdateFactAsync(Actor actor, Guid factId, FactEdit edit, CancellationToken ct)
    {
        BatchExecutor.RequireWrite(actor);
        await RunAsync(actor, [new UpdateFactOperation(
            null,
            new RecordRef(factId, null),
            edit.Value,
            edit.DateAsWritten,
            edit.PlaceAsWritten,
            edit.Date,
            edit.PlaceId is { } placeId ? new RecordRef(placeId, null) : null,
            edit.Notes)], ct);
    }

    public async Task DeleteFactAsync(Actor actor, Guid factId, CancellationToken ct)
    {
        BatchExecutor.RequireWrite(actor);
        if (!await db.Facts.AnyAsync(f => f.Id == factId, ct))
        {
            throw new BatchRejectedException("record_not_found", "The fact does not exist.");
        }

        List<BatchOperation> operations = await FactDeleteOperationsAsync(db, factId, ct);
        await RunAsync(actor, operations, ct);
    }

    public async Task UpdateRelationshipAsync(Actor actor, Guid relationshipId, string relationshipType, string? status, string? notes, CancellationToken ct)
    {
        BatchExecutor.RequireWrite(actor);
        await RunAsync(actor, [new UpdateRelationshipOperation(null, new RecordRef(relationshipId, null), relationshipType, status, notes)], ct);
    }

    public async Task DeleteRelationshipAsync(Actor actor, Guid relationshipId, CancellationToken ct)
    {
        BatchExecutor.RequireWrite(actor);
        if (!await db.Relationships.AnyAsync(r => r.Id == relationshipId, ct))
        {
            throw new BatchRejectedException("record_not_found", "The relationship does not exist.");
        }

        List<BatchOperation> operations = await RelationshipDeleteOperationsAsync(db, relationshipId, ct);
        await RunAsync(actor, operations, ct);
    }

    public async Task UpdateCitationLinkAsync(Actor actor, Guid linkId, string? quote, string? note, CancellationToken ct)
    {
        BatchExecutor.RequireWrite(actor);
        await RunAsync(actor, [new UpdateCitationLinkOperation(null, new RecordRef(linkId, null), quote, note)], ct);
    }

    public async Task DeleteCitationLinkAsync(Actor actor, Guid linkId, CancellationToken ct)
    {
        BatchExecutor.RequireWrite(actor);
        await RunAsync(actor, [new DeleteRecordOperation(null, BatchExecutor.CitationLinkRecordType, new RecordRef(linkId, null))], ct);
    }

    /// <summary>The operations that delete a fact: its citation links, its participants, then the fact, since a record still in use is refused.</summary>
    internal static async Task<List<BatchOperation>> FactDeleteOperationsAsync(KapwaDbContext db, Guid factId, CancellationToken ct)
    {
        List<BatchOperation> operations = [];
        operations.AddRange((await db.CitationLinks.Where(l => l.FactId == factId).Select(l => l.Id).ToListAsync(ct))
            .Select(id => (BatchOperation)new DeleteRecordOperation(null, BatchExecutor.CitationLinkRecordType, new RecordRef(id, null))));
        operations.AddRange((await db.FactParticipants.Where(p => p.FactId == factId).Select(p => p.Id).ToListAsync(ct))
            .Select(id => (BatchOperation)new DeleteRecordOperation(null, BatchExecutor.FactParticipantRecordType, new RecordRef(id, null))));
        operations.Add(new DeleteRecordOperation(null, BatchExecutor.FactRecordType, new RecordRef(factId, null)));
        return operations;
    }

    /// <summary>The operations that delete a relationship: its citation links, then the relationship.</summary>
    internal static async Task<List<BatchOperation>> RelationshipDeleteOperationsAsync(KapwaDbContext db, Guid relationshipId, CancellationToken ct)
    {
        List<BatchOperation> operations = [];
        operations.AddRange((await db.CitationLinks.Where(l => l.RelationshipId == relationshipId).Select(l => l.Id).ToListAsync(ct))
            .Select(id => (BatchOperation)new DeleteRecordOperation(null, BatchExecutor.CitationLinkRecordType, new RecordRef(id, null))));
        operations.Add(new DeleteRecordOperation(null, BatchExecutor.RelationshipRecordType, new RecordRef(relationshipId, null)));
        return operations;
    }

    private async Task RunAsync(Actor actor, IReadOnlyList<BatchOperation> operations, CancellationToken ct) =>
        await executor.ExecuteAsync(actor, new BatchRequest(operations, null), ct);
}

public sealed record FactEdit(string? Value, string? DateAsWritten, string? Date, string? PlaceAsWritten, Guid? PlaceId, string? Notes = null);

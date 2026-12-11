using Kapwa.Core.Batches;
using Kapwa.Core.Conclusions;
using Kapwa.Core.Model;

using Microsoft.EntityFrameworkCore;

namespace Kapwa.Core.Services;

public class ConclusionEditService(BatchExecutor executor, KapwaDbContext db)
{
    // Saves the fact's value, date, place and notes, with the citation links the edit adds and removes, in one batch.
    public async Task UpdateFactAsync(Actor actor, Guid factId, FactEdit edit, CancellationToken ct)
    {
        List<BatchOperation> operations =
        [
            new UpdateFactOperation(
                null,
                new RecordRef(factId, null),
                edit.Value,
                edit.Date,
                edit.PlaceId is { } placeId ? new RecordRef(placeId, null) : null,
                edit.Notes),
        ];
        operations.AddRange(await CitationLinkOperationsAsync(edit.AddCitations, edit.RemoveCitationLinkIds, factId, fact: true, ct));
        await RunAsync(actor, operations, ct);
    }

    public async Task DeleteFactAsync(Actor actor, Guid factId, CancellationToken ct)
    {
        if (!await db.Facts.AnyAsync(f => f.Id == factId, ct))
        {
            throw new BatchRejectedException("record_not_found", "The fact does not exist.");
        }

        List<BatchOperation> operations = await FactDeleteOperationsAsync(db, factId, ct);
        await RunAsync(actor, operations, ct);
    }

    // Saves the relationship's type, status and notes, with the citation links the edit adds and removes, in one batch.
    public async Task UpdateRelationshipAsync(Actor actor, Guid relationshipId, RelationshipEdit edit, CancellationToken ct)
    {
        List<BatchOperation> operations =
            [new UpdateRelationshipOperation(null, new RecordRef(relationshipId, null), edit.RelationshipType, edit.Status, edit.Notes)];
        operations.AddRange(await CitationLinkOperationsAsync(edit.AddCitations, edit.RemoveCitationLinkIds, relationshipId, fact: false, ct));
        await RunAsync(actor, operations, ct);
    }

    public async Task DeleteRelationshipAsync(Actor actor, Guid relationshipId, CancellationToken ct)
    {
        if (!await db.Relationships.AnyAsync(r => r.Id == relationshipId, ct))
        {
            throw new BatchRejectedException("record_not_found", "The relationship does not exist.");
        }

        List<BatchOperation> operations = await RelationshipDeleteOperationsAsync(db, relationshipId, ct);
        await RunAsync(actor, operations, ct);
    }

    public async Task DeleteCitationLinkAsync(Actor actor, Guid linkId, CancellationToken ct)
    {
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

    // The operations that remove the fact's or relationship's citation links named and link it to each citation given
    // that it has no link to yet, after that citation's last link of its kind. Only the links named go, so a link added
    // since the editor read the fact or relationship stays; a link named that is already gone is passed over, and a
    // link named that belongs to another record is refused.
    private async Task<List<BatchOperation>> CitationLinkOperationsAsync(
        IReadOnlyList<ExistingCitation>? addCitations, IReadOnlyList<Guid>? removeLinkIds, Guid targetId, bool fact, CancellationToken ct)
    {
        List<Guid> added = addCitations is null ? [] : CitingLinks.CitationIds(addCitations);
        HashSet<Guid> removed = removeLinkIds?.ToHashSet() ?? [];
        if (added.Count == 0 && removed.Count == 0)
        {
            return [];
        }

        List<CitationLink> links = await db.CitationLinks.AsNoTracking()
            .Where(l => fact ? l.FactId == targetId : l.RelationshipId == targetId)
            .ToListAsync(ct);
        if (removed.Count > 0
            && await db.CitationLinks.AnyAsync(l => removed.Contains(l.Id) && (fact ? l.FactId != targetId : l.RelationshipId != targetId), ct))
        {
            throw new BatchRejectedException("invalid_value", "A citation link to remove is not one of this record's.");
        }

        List<BatchOperation> operations = links
            .Where(l => removed.Contains(l.Id))
            .Select(l => (BatchOperation)new DeleteRecordOperation(null, BatchExecutor.CitationLinkRecordType, new RecordRef(l.Id, null)))
            .ToList();
        HashSet<Guid> kept = links.Where(l => !removed.Contains(l.Id)).Select(l => l.CitationId).ToHashSet();
        await CitingLinks.AddLinksAsync(
            db, operations, added.Where(id => !kept.Contains(id)).ToList(), new RecordRef(targetId, null), fact, createdTarget: false, refPrefix: null, ct);
        return operations;
    }

    private async Task RunAsync(Actor actor, IReadOnlyList<BatchOperation> operations, CancellationToken ct) =>
        await executor.ExecuteAsync(actor, new BatchRequest(operations, null), ct);
}

// AddCitations are citations the fact is to be cited by too, each linked unless it already is; RemoveCitationLinkIds are
// the IDs of its citation links to remove. Its other links stay as they are.
public sealed record FactEdit(
    string? Value,
    string? Date,
    Guid? PlaceId,
    string? Notes = null,
    IReadOnlyList<ExistingCitation>? AddCitations = null,
    IReadOnlyList<Guid>? RemoveCitationLinkIds = null);

// A relationship's details and the changes to its citation links, read as a fact's are.
public sealed record RelationshipEdit(
    string RelationshipType,
    string? Status,
    string? Notes = null,
    IReadOnlyList<ExistingCitation>? AddCitations = null,
    IReadOnlyList<Guid>? RemoveCitationLinkIds = null);
using Kapwa.Core.Model;
using Kapwa.Core.Reads;
using Kapwa.Core.Writes;

using Microsoft.EntityFrameworkCore;

namespace Kapwa.Core.Services;

public class RelationshipService(TreeWriter writer, TreeWrites writes, KapwaDbContext db)
{
    // Writes one parent-child relationship that cites no citation.
    public async Task<CreateRelationshipResult> CreateAsync(Actor actor, NewRelationship relationship, CancellationToken ct)
    {
        if (relationship is null)
        {
            throw new WriteRejectedException("invalid_value", "A relationship is required.");
        }

        (Guid? batchId, Guid relationshipId) = await writer.RunAsync(
            actor,
            ct => writes.CreateRelationshipAsync(
                relationship.ParentPersonId,
                relationship.ChildPersonId,
                relationship.RelationshipType ?? Vocabulary.DefaultRelationshipType,
                relationship.Status,
                relationship.Order ?? 0,
                relationship.Notes,
                ct),
            ct);
        return new CreateRelationshipResult(batchId ?? throw new InvalidOperationException("The write saved nothing."), relationshipId);
    }

    // Changes the relationship's type, status or notes the patch gives, empties its status or notes when Clear lists them and keeps the rest.
    public async Task<UpdateResult> PatchAsync(Actor actor, Guid relationshipId, RelationshipPatch patch, CancellationToken ct)
    {
        HashSet<string> clear = PatchValues.Cleared(patch.Clear, ["status", "notes"]);
        Guid? batchId = await writer.RunAsync(
            actor,
            async ct =>
            {
                Relationship stored = await db.Relationships.AsNoTracking().SingleOrDefaultAsync(r => r.Id == relationshipId, ct)
                    ?? throw new WriteRejectedException("record_not_found", "The relationship does not exist.");
                await writes.UpdateRelationshipAsync(
                    relationshipId,
                    patch.RelationshipType ?? stored.RelationshipType,
                    PatchValues.Overlay("status", patch.Status, stored.Status, clear),
                    PatchValues.Overlay("notes", patch.Notes, stored.Notes, clear),
                    ct);
            },
            ct);
        return new UpdateResult(batchId, relationshipId);
    }

    // Saves the relationship's type, status and notes, with the citation links the edit adds and removes, in one batch.
    public async Task UpdateAsync(Actor actor, Guid relationshipId, RelationshipEdit edit, CancellationToken ct)
    {
        await writer.RunAsync(
            actor,
            async ct =>
            {
                await writes.UpdateRelationshipAsync(relationshipId, edit.RelationshipType, edit.Status, edit.Notes, ct);
                await CitingLinks.ChangeLinksAsync(db, writes, edit.AddCitations, edit.RemoveCitationLinkIds, relationshipId, fact: false, ct);
            },
            ct);
    }

    // Deletes a relationship with its citation links.
    public async Task DeleteAsync(Actor actor, Guid relationshipId, CancellationToken ct) =>
        await DeleteAsync(actor, relationshipId, refuseCited: false, ct);

    // Deletes a relationship that no citation cites, and refuses one a citation cites.
    public async Task<DeleteResult> DeleteUncitedAsync(Actor actor, Guid relationshipId, CancellationToken ct) =>
        new(await DeleteAsync(actor, relationshipId, refuseCited: true, ct));

    private async Task<Guid?> DeleteAsync(Actor actor, Guid relationshipId, bool refuseCited, CancellationToken ct) =>
        await writer.RunAsync(
            actor,
            async ct =>
            {
                if (!await db.Relationships.AnyAsync(r => r.Id == relationshipId, ct))
                {
                    throw new WriteRejectedException("record_not_found", "The relationship does not exist.");
                }

                if (refuseCited && await db.CitationLinks.AnyAsync(l => l.RelationshipId == relationshipId, ct))
                {
                    throw new WriteRejectedException("record_in_use", "A citation cites the relationship, so it cannot be deleted.");
                }

                await DeleteRelationshipRecordsAsync(writes, db, relationshipId, ct);
            },
            ct);

    /// <summary>Deletes a relationship: its citation links, then the relationship.</summary>
    internal static async Task DeleteRelationshipRecordsAsync(TreeWrites writes, KapwaDbContext db, Guid relationshipId, CancellationToken ct)
    {
        foreach (Guid id in await db.CitationLinks.Where(l => l.RelationshipId == relationshipId).Select(l => l.Id).ToListAsync(ct))
        {
            await writes.DeleteAsync(RecordTypes.CitationLink, id, ct);
        }

        await writes.DeleteAsync(RecordTypes.Relationship, relationshipId, ct);
    }
}

public sealed record NewRelationship(Guid ParentPersonId, Guid ChildPersonId, string? RelationshipType = null, string? Status = null, int? Order = null, string? Notes = null);

// The values a change to a relationship gives; a value left null keeps what is stored, and a name listed in Clear empties its value.
public sealed record RelationshipPatch(string? RelationshipType = null, string? Status = null, string? Notes = null, IReadOnlyList<string>? Clear = null);

// A relationship's details and the changes to its citation links, read as a fact's are.
public sealed record RelationshipEdit(
    string RelationshipType,
    string? Status,
    string? Notes = null,
    IReadOnlyList<ExistingCitation>? AddCitations = null,
    IReadOnlyList<Guid>? RemoveCitationLinkIds = null);

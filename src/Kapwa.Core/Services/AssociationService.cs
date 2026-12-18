using Kapwa.Core.Model;
using Kapwa.Core.Reads;
using Kapwa.Core.Writes;

using Microsoft.EntityFrameworkCore;

namespace Kapwa.Core.Services;

public class AssociationService(TreeWriter writer, TreeWrites writes, KapwaDbContext db)
{
    // Writes one association from a person to another, citing the citations given.
    public async Task<CreateAssociationResult> CreateAsync(Actor actor, NewAssociation association, CancellationToken ct)
    {
        if (association is null)
        {
            throw new WriteRejectedException("invalid_value", "An association is required.");
        }

        (Guid? batchId, Guid associationId) = await writer.RunAsync(
            actor,
            async ct =>
            {
                Guid id = await writes.CreateAssociationAsync(
                    association.FromPersonId, association.ToPersonId, association.Role, association.Order ?? 0, association.Notes, ct);
                if (association.Citations is not null)
                {
                    await CitingLinks.AddLinksAsync(
                        db, writes, CitingLinks.CitationIds(association.Citations), id, LinkTarget.Association, createdTarget: true, ct);
                }

                return id;
            },
            ct);
        return new CreateAssociationResult(batchId ?? throw new InvalidOperationException("The write saved nothing."), associationId);
    }

    // Changes the association's role or notes the patch gives, empties its notes when Clear lists them and keeps the rest.
    public async Task<UpdateResult> PatchAsync(Actor actor, Guid associationId, AssociationPatch patch, CancellationToken ct)
    {
        HashSet<string> clear = PatchValues.Cleared(patch.Clear, ["notes"]);
        Guid? batchId = await writer.RunAsync(
            actor,
            async ct =>
            {
                Association stored = await db.Associations.AsNoTracking().SingleOrDefaultAsync(a => a.Id == associationId, ct)
                    ?? throw new WriteRejectedException("record_not_found", "The association does not exist.");
                await writes.UpdateAssociationAsync(
                    associationId,
                    patch.Role ?? stored.Role,
                    PatchValues.Overlay("notes", patch.Notes, stored.Notes, clear),
                    ct);
                await CitingLinks.ChangeLinksAsync(db, writes, patch.AddCitations, patch.RemoveCitationLinkIds, associationId, LinkTarget.Association, ct);
            },
            ct);
        return new UpdateResult(batchId, associationId);
    }

    // Saves the association's role and notes, with the citation links the edit adds and removes, in one batch.
    public async Task UpdateAsync(Actor actor, Guid associationId, AssociationEdit edit, CancellationToken ct)
    {
        await writer.RunAsync(
            actor,
            async ct =>
            {
                await writes.UpdateAssociationAsync(associationId, edit.Role, edit.Notes, ct);
                await CitingLinks.ChangeLinksAsync(db, writes, edit.AddCitations, edit.RemoveCitationLinkIds, associationId, LinkTarget.Association, ct);
            },
            ct);
    }

    // Deletes an association with its citation links.
    public async Task DeleteAsync(Actor actor, Guid associationId, CancellationToken ct) =>
        await DeleteAsync(actor, associationId, refuseCited: false, ct);

    // Deletes an association that no citation cites, and refuses one a citation cites.
    public async Task<DeleteResult> DeleteUncitedAsync(Actor actor, Guid associationId, CancellationToken ct) =>
        new(await DeleteAsync(actor, associationId, refuseCited: true, ct));

    private async Task<Guid?> DeleteAsync(Actor actor, Guid associationId, bool refuseCited, CancellationToken ct) =>
        await writer.RunAsync(
            actor,
            ct => CitingLinks.DeleteCitedRecordAsync(writes, db, LinkTarget.Association, associationId, refuseCited, "association", ct),
            ct);

    /// <summary>Deletes an association: its citation links, then the association.</summary>
    internal static Task DeleteAssociationRecordsAsync(TreeWrites writes, KapwaDbContext db, Guid associationId, CancellationToken ct) =>
        CitingLinks.DeleteTargetAsync(writes, db, LinkTarget.Association, associationId, ct);
}

public sealed record NewAssociation(
    Guid FromPersonId,
    Guid ToPersonId,
    string Role,
    int? Order = null,
    string? Notes = null,
    IReadOnlyList<ExistingCitation>? Citations = null);

// The values a change to an association gives; a value left null keeps what is stored, and a name listed in Clear empties its value.
public sealed record AssociationPatch(
    string? Role = null,
    string? Notes = null,
    IReadOnlyList<string>? Clear = null,
    IReadOnlyList<ExistingCitation>? AddCitations = null,
    IReadOnlyList<Guid>? RemoveCitationLinkIds = null);

// An association's details and the changes to its citation links, read as a relationship's are.
public sealed record AssociationEdit(
    string Role,
    string? Notes = null,
    IReadOnlyList<ExistingCitation>? AddCitations = null,
    IReadOnlyList<Guid>? RemoveCitationLinkIds = null);

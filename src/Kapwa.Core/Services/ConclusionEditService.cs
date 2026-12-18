using Kapwa.Core.Conclusions;
using Kapwa.Core.Model;
using Kapwa.Core.Reads;
using Kapwa.Core.Writes;

using Microsoft.EntityFrameworkCore;

namespace Kapwa.Core.Services;

public class ConclusionEditService(TreeWriter writer, TreeWrites writes, KapwaDbContext db)
{
    // Saves the fact's value, date, place and notes, with the citation links the edit adds and removes, in one batch.
    public async Task UpdateFactAsync(Actor actor, Guid factId, FactEdit edit, CancellationToken ct)
    {
        await writer.RunAsync(
            actor,
            async ct =>
            {
                await writes.UpdateFactAsync(factId, edit.Value, edit.Date, edit.PlaceId, edit.Notes, ct);
                await ChangeCitationLinksAsync(edit.AddCitations, edit.RemoveCitationLinkIds, factId, fact: true, ct);
            },
            ct);
    }

    // Changes a person, a place, a fact or a relationship, by kind, as PatchPersonAsync, PatchPlaceAsync, PatchFactAsync or
    // PatchRelationshipAsync does.
    public Task<UpdateConclusionResult> PatchAsync(Actor actor, string kind, Guid id, ConclusionPatch patch, CancellationToken ct) => kind switch
    {
        PersonKind => PatchPersonAsync(actor, id, patch, ct),
        PlaceKind => PatchPlaceAsync(actor, id, patch, ct),
        FactKind => PatchFactAsync(actor, id, patch, ct),
        RelationshipKind => PatchRelationshipAsync(actor, id, patch, ct),
        _ => throw new WriteRejectedException("invalid_value", "The kind must be person, place, fact or relationship."),
    };

    // Changes the person's notes when the patch gives them, empties them when Clear lists them and keeps the sex.
    public async Task<UpdateConclusionResult> PatchPersonAsync(Actor actor, Guid personId, ConclusionPatch patch, CancellationToken ct)
    {
        HashSet<string> clear = CheckPatch(patch, PersonKind);
        Guid? batchId = await writer.RunAsync(
            actor,
            async ct =>
            {
                Person stored = await db.Persons.AsNoTracking().SingleOrDefaultAsync(p => p.Id == personId, ct)
                    ?? throw new WriteRejectedException("record_not_found", "The person does not exist.");
                await writes.UpdatePersonAsync(personId, stored.Sex, PatchValues.Overlay("notes", patch.Notes, stored.Notes, clear), ct);
            },
            ct);
        return new UpdateConclusionResult(batchId, personId);
    }

    // Changes the place's notes when the patch gives them, empties them when Clear lists them and keeps its names and parent.
    public async Task<UpdateConclusionResult> PatchPlaceAsync(Actor actor, Guid placeId, ConclusionPatch patch, CancellationToken ct)
    {
        HashSet<string> clear = CheckPatch(patch, PlaceKind);
        Guid? batchId = await writer.RunAsync(
            actor,
            async ct =>
            {
                Place? stored = await db.Places.AsNoTracking().SingleOrDefaultAsync(p => p.Id == placeId, ct);
                if (stored is null)
                {
                    throw await ReadQueries.MergedPlaceAsync(db, placeId, ct) is { } keptId
                        ? TreeWrites.PlaceMerged(placeId, keptId)
                        : new WriteRejectedException("record_not_found", "The place does not exist.");
                }

                await writes.UpdatePlaceAsync(placeId, stored.Name, stored.ParentPlaceId, PatchValues.Overlay("notes", patch.Notes, stored.Notes, clear), ct);
            },
            ct);
        return new UpdateConclusionResult(batchId, placeId);
    }

    // Changes the fact's value, date, place or notes the patch gives, empties those it lists in Clear and keeps the rest.
    public async Task<UpdateConclusionResult> PatchFactAsync(Actor actor, Guid factId, ConclusionPatch patch, CancellationToken ct)
    {
        HashSet<string> clear = CheckPatch(patch, FactKind);
        Guid? batchId = await writer.RunAsync(
            actor,
            async ct =>
            {
                Fact stored = await db.Facts.AsNoTracking().SingleOrDefaultAsync(f => f.Id == factId, ct)
                    ?? throw new WriteRejectedException("record_not_found", "The fact does not exist.");
                await writes.UpdateFactAsync(
                    factId,
                    PatchValues.Overlay("value", patch.Value, stored.Value, clear),
                    PatchValues.Overlay("date", patch.Date, stored.Date, clear),
                    PatchValues.Overlay("placeId", patch.PlaceId, stored.PlaceId, clear),
                    PatchValues.Overlay("notes", patch.Notes, stored.Notes, clear),
                    ct);
            },
            ct);
        return new UpdateConclusionResult(batchId, factId);
    }

    // Changes the relationship's type, status or notes the patch gives, empties its status or notes when Clear lists them and keeps the rest.
    public async Task<UpdateConclusionResult> PatchRelationshipAsync(Actor actor, Guid relationshipId, ConclusionPatch patch, CancellationToken ct)
    {
        HashSet<string> clear = CheckPatch(patch, RelationshipKind);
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
        return new UpdateConclusionResult(batchId, relationshipId);
    }

    // Deletes a fact or relationship that no citation cites, and refuses one a citation cites.
    public async Task<DeleteConclusionResult> DeleteUncitedAsync(Actor actor, string kind, Guid id, CancellationToken ct)
    {
        bool fact = IsFact(kind);
        Guid? batchId = await writer.RunAsync(
            actor,
            async ct =>
            {
                if (fact ? !await db.Facts.AnyAsync(f => f.Id == id, ct) : !await db.Relationships.AnyAsync(r => r.Id == id, ct))
                {
                    throw new WriteRejectedException("record_not_found", $"The {kind} does not exist.");
                }

                if (await db.CitationLinks.AnyAsync(l => fact ? l.FactId == id : l.RelationshipId == id, ct))
                {
                    throw new WriteRejectedException("record_in_use", $"A citation cites the {kind}, so it cannot be deleted.");
                }

                if (fact)
                {
                    await DeleteFactRecordsAsync(writes, db, id, ct);
                }
                else
                {
                    await DeleteRelationshipRecordsAsync(writes, db, id, ct);
                }
            },
            ct);
        return new DeleteConclusionResult(batchId);
    }

    private const string PersonKind = "person";
    private const string PlaceKind = "place";
    private const string FactKind = "fact";
    private const string RelationshipKind = "relationship";

    // Whether a conclusion kind that can be deleted names a fact rather than a relationship; any other kind is refused.
    private static bool IsFact(string kind) => kind switch
    {
        FactKind => true,
        RelationshipKind => false,
        _ => throw new WriteRejectedException("invalid_value", "The kind must be fact or relationship."),
    };

    // Refuses a patch that gives a value of another kind or lists a name it cannot empty; a value both given and emptied is
    // refused as it is read.
    private static HashSet<string> CheckPatch(ConclusionPatch patch, string kind)
    {
        bool factValues = patch.Value is not null || patch.Date is not null || patch.PlaceId is not null;
        bool relationshipValues = patch.RelationshipType is not null || patch.Status is not null;
        (string[] clearable, bool otherKind, string refusal) = kind switch
        {
            PersonKind => (new[] { "notes" }, factValues || relationshipValues,
                "value, date, placeId, relationshipType and status belong to a fact or a relationship, not a person."),
            PlaceKind => (new[] { "notes" }, factValues || relationshipValues,
                "value, date, placeId, relationshipType and status belong to a fact or a relationship, not a place."),
            FactKind => (new[] { "value", "date", "placeId", "notes" }, relationshipValues,
                "relationshipType and status belong to a relationship, not a fact."),
            _ => (new[] { "status", "notes" }, factValues,
                "value, date and placeId belong to a fact, not a relationship."),
        };

        HashSet<string> clear = PatchValues.Cleared(patch.Clear, clearable);
        if (otherKind)
        {
            throw new WriteRejectedException("invalid_value", refusal);
        }

        return clear;
    }

    public async Task DeleteFactAsync(Actor actor, Guid factId, CancellationToken ct)
    {
        await writer.RunAsync(
            actor,
            async ct =>
            {
                if (!await db.Facts.AnyAsync(f => f.Id == factId, ct))
                {
                    throw new WriteRejectedException("record_not_found", "The fact does not exist.");
                }

                await DeleteFactRecordsAsync(writes, db, factId, ct);
            },
            ct);
    }

    // Saves the relationship's type, status and notes, with the citation links the edit adds and removes, in one batch.
    public async Task UpdateRelationshipAsync(Actor actor, Guid relationshipId, RelationshipEdit edit, CancellationToken ct)
    {
        await writer.RunAsync(
            actor,
            async ct =>
            {
                await writes.UpdateRelationshipAsync(relationshipId, edit.RelationshipType, edit.Status, edit.Notes, ct);
                await ChangeCitationLinksAsync(edit.AddCitations, edit.RemoveCitationLinkIds, relationshipId, fact: false, ct);
            },
            ct);
    }

    public async Task DeleteRelationshipAsync(Actor actor, Guid relationshipId, CancellationToken ct)
    {
        await writer.RunAsync(
            actor,
            async ct =>
            {
                if (!await db.Relationships.AnyAsync(r => r.Id == relationshipId, ct))
                {
                    throw new WriteRejectedException("record_not_found", "The relationship does not exist.");
                }

                await DeleteRelationshipRecordsAsync(writes, db, relationshipId, ct);
            },
            ct);
    }

    public async Task DeleteCitationLinkAsync(Actor actor, Guid linkId, CancellationToken ct) =>
        await writer.RunAsync(actor, ct => writes.DeleteAsync(RecordTypes.CitationLink, linkId, ct), ct);

    /// <summary>Deletes a fact: its citation links, its participants, then the fact, since a record still in use is refused.</summary>
    internal static async Task DeleteFactRecordsAsync(TreeWrites writes, KapwaDbContext db, Guid factId, CancellationToken ct)
    {
        foreach (Guid id in await db.CitationLinks.Where(l => l.FactId == factId).Select(l => l.Id).ToListAsync(ct))
        {
            await writes.DeleteAsync(RecordTypes.CitationLink, id, ct);
        }

        foreach (Guid id in await db.FactParticipants.Where(p => p.FactId == factId).Select(p => p.Id).ToListAsync(ct))
        {
            await writes.DeleteAsync(RecordTypes.FactParticipant, id, ct);
        }

        await writes.DeleteAsync(RecordTypes.Fact, factId, ct);
    }

    /// <summary>Deletes a relationship: its citation links, then the relationship.</summary>
    internal static async Task DeleteRelationshipRecordsAsync(TreeWrites writes, KapwaDbContext db, Guid relationshipId, CancellationToken ct)
    {
        foreach (Guid id in await db.CitationLinks.Where(l => l.RelationshipId == relationshipId).Select(l => l.Id).ToListAsync(ct))
        {
            await writes.DeleteAsync(RecordTypes.CitationLink, id, ct);
        }

        await writes.DeleteAsync(RecordTypes.Relationship, relationshipId, ct);
    }

    // Removes the fact's or relationship's citation links named and links it to each citation given that it has no
    // link to yet, after that citation's last link of its kind. Only the links named go, so a link added
    // since the editor read the fact or relationship stays; a link named that is already gone is passed over, and a
    // link named that belongs to another record is refused.
    private async Task ChangeCitationLinksAsync(
        IReadOnlyList<ExistingCitation>? addCitations, IReadOnlyList<Guid>? removeLinkIds, Guid targetId, bool fact, CancellationToken ct)
    {
        List<Guid> added = addCitations is null ? [] : CitingLinks.CitationIds(addCitations);
        HashSet<Guid> removed = removeLinkIds?.ToHashSet() ?? [];
        if (added.Count == 0 && removed.Count == 0)
        {
            return;
        }

        List<CitationLink> links = await db.CitationLinks.AsNoTracking()
            .Where(l => fact ? l.FactId == targetId : l.RelationshipId == targetId)
            .ToListAsync(ct);
        if (removed.Count > 0
            && await db.CitationLinks.AnyAsync(l => removed.Contains(l.Id) && (fact ? l.FactId != targetId : l.RelationshipId != targetId), ct))
        {
            throw new WriteRejectedException("invalid_value", "A citation link to remove is not one of this record's.");
        }

        foreach (CitationLink link in links.Where(l => removed.Contains(l.Id)))
        {
            await writes.DeleteAsync(RecordTypes.CitationLink, link.Id, ct);
        }

        HashSet<Guid> kept = links.Where(l => !removed.Contains(l.Id)).Select(l => l.CitationId).ToHashSet();
        await CitingLinks.AddLinksAsync(
            db, writes, added.Where(id => !kept.Contains(id)).ToList(), targetId, fact, createdTarget: false, ct);
    }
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
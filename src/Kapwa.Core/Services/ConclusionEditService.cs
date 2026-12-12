using Kapwa.Core.Conclusions;
using Kapwa.Core.Model;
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
                WritePlan plan = new();
                plan.Add(ct => writes.UpdateFactAsync(factId, edit.Value, edit.Date, edit.PlaceId, edit.Notes, ct));
                await AddCitationLinkChangesAsync(plan, edit.AddCitations, edit.RemoveCitationLinkIds, factId, fact: true, ct);
                await plan.RunAsync(ct);
            },
            ct);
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

                WritePlan plan = new();
                await AddFactDeleteAsync(plan, writes, db, factId, ct);
                await plan.RunAsync(ct);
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
                WritePlan plan = new();
                plan.Add(ct => writes.UpdateRelationshipAsync(relationshipId, edit.RelationshipType, edit.Status, edit.Notes, ct));
                await AddCitationLinkChangesAsync(plan, edit.AddCitations, edit.RemoveCitationLinkIds, relationshipId, fact: false, ct);
                await plan.RunAsync(ct);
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

                WritePlan plan = new();
                await AddRelationshipDeleteAsync(plan, writes, db, relationshipId, ct);
                await plan.RunAsync(ct);
            },
            ct);
    }

    public async Task DeleteCitationLinkAsync(Actor actor, Guid linkId, CancellationToken ct)
    {
        WritePlan plan = new();
        plan.Add(ct => writes.DeleteAsync(RecordTypes.CitationLink, linkId, ct));
        await writer.RunAsync(actor, plan.RunAsync, ct);
    }

    /// <summary>Adds the steps that delete a fact: its citation links, its participants, then the fact, since a record still in use is refused.</summary>
    internal static async Task AddFactDeleteAsync(WritePlan plan, TreeWrites writes, KapwaDbContext db, Guid factId, CancellationToken ct)
    {
        foreach (Guid id in await db.CitationLinks.Where(l => l.FactId == factId).Select(l => l.Id).ToListAsync(ct))
        {
            plan.Add(ct => writes.DeleteAsync(RecordTypes.CitationLink, id, ct));
        }

        foreach (Guid id in await db.FactParticipants.Where(p => p.FactId == factId).Select(p => p.Id).ToListAsync(ct))
        {
            plan.Add(ct => writes.DeleteAsync(RecordTypes.FactParticipant, id, ct));
        }

        plan.Add(ct => writes.DeleteAsync(RecordTypes.Fact, factId, ct));
    }

    /// <summary>Adds the steps that delete a relationship: its citation links, then the relationship.</summary>
    internal static async Task AddRelationshipDeleteAsync(WritePlan plan, TreeWrites writes, KapwaDbContext db, Guid relationshipId, CancellationToken ct)
    {
        foreach (Guid id in await db.CitationLinks.Where(l => l.RelationshipId == relationshipId).Select(l => l.Id).ToListAsync(ct))
        {
            plan.Add(ct => writes.DeleteAsync(RecordTypes.CitationLink, id, ct));
        }

        plan.Add(ct => writes.DeleteAsync(RecordTypes.Relationship, relationshipId, ct));
    }

    // Adds the steps that remove the fact's or relationship's citation links named and link it to each citation given
    // that it has no link to yet, after that citation's last link of its kind. Only the links named go, so a link added
    // since the editor read the fact or relationship stays; a link named that is already gone is passed over, and a
    // link named that belongs to another record is refused.
    private async Task AddCitationLinkChangesAsync(
        WritePlan plan, IReadOnlyList<ExistingCitation>? addCitations, IReadOnlyList<Guid>? removeLinkIds, Guid targetId, bool fact, CancellationToken ct)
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
            Guid linkId = link.Id;
            plan.Add(ct => writes.DeleteAsync(RecordTypes.CitationLink, linkId, ct));
        }

        HashSet<Guid> kept = links.Where(l => !removed.Contains(l.Id)).Select(l => l.CitationId).ToHashSet();
        await CitingLinks.AddLinksAsync(
            db, plan, writes, added.Where(id => !kept.Contains(id)).ToList(), new PlanId(targetId, null), fact, createdTarget: false, refPrefix: null, ct);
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
using Kapwa.Core.Model;
using Kapwa.Core.Reads;
using Kapwa.Core.Writes;

using Microsoft.EntityFrameworkCore;

namespace Kapwa.Core.Services;

public class FactService(TreeWriter writer, TreeWrites writes, KapwaDbContext db)
{
    // Writes one fact that cites no citation, with its participants.
    public async Task<CreateFactResult> CreateAsync(Actor actor, NewFact fact, CancellationToken ct)
    {
        if (fact is null)
        {
            throw new WriteRejectedException("invalid_value", "A fact is required.");
        }

        CheckParticipants(fact);
        (Guid? batchId, Guid factId) = await writer.RunAsync(actor, ct => AddFactAsync(writes, fact, fact.Order ?? 0, ct), ct);
        return new CreateFactResult(batchId ?? throw new InvalidOperationException("The write saved nothing."), factId);
    }

    // Changes the fact's value, military force, unit, rank, date, place or notes the patch gives, empties those it lists in Clear and keeps the rest.
    public async Task<UpdateResult> PatchAsync(Actor actor, Guid factId, FactPatch patch, CancellationToken ct)
    {
        HashSet<string> clear = PatchValues.Cleared(patch.Clear, ["value", "militaryForce", "unit", "rank", "date", "placeId", "notes"]);
        Guid? batchId = await writer.RunAsync(
            actor,
            async ct =>
            {
                Fact stored = await db.Facts.AsNoTracking().SingleOrDefaultAsync(f => f.Id == factId, ct)
                    ?? throw new WriteRejectedException("record_not_found", "The fact does not exist.");
                await writes.UpdateFactAsync(
                    factId,
                    PatchValues.Overlay("value", patch.Value, stored.Value, clear),
                    FactTypeFields.Of(
                        PatchValues.Overlay("militaryForce", patch.MilitaryForce, stored.Fields?.MilitaryForce, clear),
                        PatchValues.Overlay("unit", patch.Unit, stored.Fields?.Unit, clear),
                        PatchValues.Overlay("rank", patch.Rank, stored.Fields?.Rank, clear)),
                    PatchValues.Overlay("date", patch.Date, stored.Date, clear),
                    PatchValues.Overlay("placeId", patch.PlaceId, stored.PlaceId, clear),
                    PatchValues.Overlay("notes", patch.Notes, stored.Notes, clear),
                    ct);
            },
            ct);
        return new UpdateResult(batchId, factId);
    }

    // Saves the fact's value, military force, unit, rank, date, place and notes, with the citation links the edit adds and removes, in one batch.
    public async Task UpdateAsync(Actor actor, Guid factId, FactEdit edit, CancellationToken ct)
    {
        await writer.RunAsync(
            actor,
            async ct =>
            {
                await writes.UpdateFactAsync(factId, edit.Value, FactTypeFields.Of(edit.MilitaryForce, edit.Unit, edit.Rank), edit.Date, edit.PlaceId, edit.Notes, ct);
                await CitingLinks.ChangeLinksAsync(db, writes, edit.AddCitations, edit.RemoveCitationLinkIds, factId, LinkTarget.Fact, ct);
            },
            ct);
    }

    // Deletes a fact with its citation links.
    public async Task DeleteAsync(Actor actor, Guid factId, CancellationToken ct) =>
        await DeleteAsync(actor, factId, refuseCited: false, ct);

    // Deletes a fact that no citation cites, and refuses one a citation cites.
    public async Task<DeleteResult> DeleteUncitedAsync(Actor actor, Guid factId, CancellationToken ct) =>
        new(await DeleteAsync(actor, factId, refuseCited: true, ct));

    private async Task<Guid?> DeleteAsync(Actor actor, Guid factId, bool refuseCited, CancellationToken ct) =>
        await writer.RunAsync(
            actor,
            async ct =>
            {
                if (!await db.Facts.AnyAsync(f => f.Id == factId, ct))
                {
                    throw new WriteRejectedException("record_not_found", "The fact does not exist.");
                }

                if (refuseCited && await db.CitationLinks.AnyAsync(l => l.FactId == factId, ct))
                {
                    throw new WriteRejectedException("record_in_use", "A citation cites the fact, so it cannot be deleted.");
                }

                await DeleteFactRecordsAsync(writes, db, factId, ct);
            },
            ct);

    internal static void CheckParticipants(NewFact fact)
    {
        ParticipantRules.RequireList(fact.Participants, "A fact");
        ParticipantRules.RequireParticipants(fact.Participants, p => p.Role, p => p.PersonId, fact.Type, "A fact");
    }

    // Writes a fact at the given order, then its participants, and answers the fact's ID.
    internal static Task<Guid> AddFactAsync(TreeWrites writes, NewFact fact, int order, CancellationToken ct) =>
        AddFactAsync(
            writes, fact.Type, fact.Value, FactTypeFields.Of(fact.MilitaryForce, fact.Unit, fact.Rank), fact.Date, fact.PlaceId, order, fact.Notes,
            fact.Participants.Select(p => (p.PersonId, p.Role, p.RoleAsWritten)), ct);

    // Writes a fact, then one participant for each person given, and answers the fact's ID.
    internal static async Task<Guid> AddFactAsync(
        TreeWrites writes,
        string type,
        string? value,
        FactTypeFields? fields,
        string? date,
        Guid? placeId,
        int order,
        string? notes,
        IEnumerable<(Guid PersonId, string Role, string? RoleAsWritten)> participants,
        CancellationToken ct)
    {
        Guid factId = await writes.CreateFactAsync(type, value, fields, date, placeId, order, notes, ct);
        foreach ((Guid personId, string role, string? roleAsWritten) in participants)
        {
            await writes.CreateFactParticipantAsync(factId, personId, role, roleAsWritten, ct);
        }

        return factId;
    }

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
}

public sealed record NewFact(string Type, IReadOnlyList<NewFactParticipant> Participants, string? Value = null, string? Date = null, Guid? PlaceId = null, int? Order = null, string? Notes = null, string? MilitaryForce = null, string? Unit = null, string? Rank = null);

public sealed record NewFactParticipant(Guid PersonId, string Role, string? RoleAsWritten = null);

// The values a change to a fact gives; a value left null keeps what is stored, and a name listed in Clear empties its value.
public sealed record FactPatch(string? Value = null, string? Date = null, Guid? PlaceId = null, string? Notes = null, IReadOnlyList<string>? Clear = null, string? MilitaryForce = null, string? Unit = null, string? Rank = null);

// AddCitations are citations the fact is to be cited by too, each linked unless it already is; RemoveCitationLinkIds are
// the IDs of its citation links to remove. Its other links stay as they are.
public sealed record FactEdit(
    string? Value,
    string? Date,
    Guid? PlaceId,
    string? Notes = null,
    IReadOnlyList<ExistingCitation>? AddCitations = null,
    IReadOnlyList<Guid>? RemoveCitationLinkIds = null,
    string? MilitaryForce = null,
    string? Unit = null,
    string? Rank = null);

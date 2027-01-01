using Kapwa.Core.Model;
using Kapwa.Core.Reads;
using Kapwa.Core.Writes;

using Microsoft.EntityFrameworkCore;

namespace Kapwa.Core.Services;

public class PossibleMatchService(TreeWriter writer, TreeWrites writes, KapwaDbContext db)
{
    // Records that two people may be the same person.
    public async Task<CreatePossibleMatchResult> CreateAsync(Actor actor, NewPossibleMatch match, CancellationToken ct)
    {
        if (match is null)
        {
            throw new WriteRejectedException("invalid_value", "A possible match is required.");
        }

        (Guid? batchId, Guid possibleMatchId) = await writer.RunAsync(
            actor,
            ct => writes.CreatePossibleMatchAsync(match.PersonId, match.OtherPersonId, match.Status, match.Notes, ct),
            ct);
        return new CreatePossibleMatchResult(batchId ?? throw new InvalidOperationException("The write saved nothing."), possibleMatchId);
    }

    // Changes the possible match's status or notes the patch gives, empties those Clear lists and keeps the rest.
    public async Task<UpdateResult> PatchAsync(Actor actor, Guid possibleMatchId, PossibleMatchPatch patch, CancellationToken ct)
    {
        HashSet<string> clear = PatchValues.Cleared(patch.Clear, ["status", "notes"]);
        Guid? batchId = await writer.RunAsync(
            actor,
            async ct =>
            {
                PossibleMatch stored = await db.PossibleMatches.AsNoTracking().SingleOrDefaultAsync(m => m.Id == possibleMatchId, ct)
                    ?? throw new WriteRejectedException("record_not_found", "The possible match does not exist.");
                await writes.UpdatePossibleMatchAsync(
                    possibleMatchId,
                    PatchValues.Overlay("status", patch.Status, stored.Status, clear),
                    PatchValues.Overlay("notes", patch.Notes, stored.Notes, clear),
                    ct);
            },
            ct);
        return new UpdateResult(batchId, possibleMatchId);
    }

    // Saves the possible match's status and notes.
    public async Task UpdateAsync(Actor actor, Guid possibleMatchId, PossibleMatchEdit edit, CancellationToken ct) =>
        await writer.RunAsync(actor, ct => writes.UpdatePossibleMatchAsync(possibleMatchId, edit.Status, edit.Notes, ct), ct);

    public async Task<DeleteResult> DeleteAsync(Actor actor, Guid possibleMatchId, CancellationToken ct) =>
        new(await writer.RunAsync(actor, ct => writes.DeleteAsync(RecordTypes.PossibleMatch, possibleMatchId, ct), ct));
}

public sealed record NewPossibleMatch(Guid PersonId, Guid OtherPersonId, string? Status = null, string? Notes = null);

// The values a change to a possible match gives; a value left null keeps what is stored, and a name listed in Clear empties its value.
public sealed record PossibleMatchPatch(string? Status = null, string? Notes = null, IReadOnlyList<string>? Clear = null);

// A possible match's details as they are to be; a value left null is emptied.
public sealed record PossibleMatchEdit(string? Status = null, string? Notes = null);

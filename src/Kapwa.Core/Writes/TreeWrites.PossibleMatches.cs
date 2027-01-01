using Kapwa.Core.Model;

using Microsoft.EntityFrameworkCore;

namespace Kapwa.Core.Writes;

public partial class TreeWrites
{
    public async Task<Guid> CreatePossibleMatchAsync(Guid person, Guid otherPerson, string? status, string? notes, CancellationToken ct)
    {
        RequireRun();
        CheckPossibleMatchStatus(status);
        CheckText(notes, TextLimits.Notes);

        (Guid firstPersonId, Guid secondPersonId) = await ResolvePairAsync(person, otherPerson, null, ct);

        PossibleMatch match = new()
        {
            CreatedAt = clock.GetUtcNow(),
            FirstPersonId = firstPersonId,
            SecondPersonId = secondPersonId,
            Status = status,
            Notes = notes,
        };
        db.PossibleMatches.Add(match);
        await db.SaveChangesAsync(ct);
        return match.Id;
    }

    public async Task UpdatePossibleMatchAsync(Guid possibleMatchId, string? status, string? notes, CancellationToken ct)
    {
        RequireRun();
        CheckText(notes, TextLimits.Notes);

        PossibleMatch match = await LoadAsync<PossibleMatch>(possibleMatchId, ct);
        CheckPossibleMatchStatus(status);
        match.Status = status;
        match.Notes = notes;
        MarkUpdated(match);
        await db.SaveChangesAsync(ct);
    }

    public async Task MovePossibleMatchAsync(Guid possibleMatchId, Guid person, Guid otherPerson, CancellationToken ct)
    {
        RequireRun();

        PossibleMatch match = await LoadAsync<PossibleMatch>(possibleMatchId, ct);
        (match.FirstPersonId, match.SecondPersonId) = await ResolvePairAsync(person, otherPerson, possibleMatchId, ct);
        MarkUpdated(match);
        await db.SaveChangesAsync(ct);
    }

    // The two people of a possible match, the lower ID first, refused with possible_match_exists when a live one other than the one
    // named has them already.
    private async Task<(Guid First, Guid Second)> ResolvePairAsync(Guid person, Guid otherPerson, Guid? except, CancellationToken ct)
    {
        (Guid first, Guid second) = await ResolveTwoPersonsAsync(
            person, otherPerson, "invalid_possible_match", "A possible match needs two different persons.", ct);
        if (first.CompareTo(second) > 0)
        {
            (first, second) = (second, first);
        }

        if (await db.PossibleMatches.AnyAsync(m => m.FirstPersonId == first && m.SecondPersonId == second && m.Id != except, ct))
        {
            throw new WriteRejectedException("possible_match_exists", "These two people already have a possible match between them.");
        }

        return (first, second);
    }

    private static void CheckPossibleMatchStatus(string? status) =>
        CheckOptionalMember(status, Vocabulary.PossibleMatchStatuses, "invalid_value", "The possible match status");
}

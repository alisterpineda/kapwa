using Microsoft.EntityFrameworkCore;

namespace Kapwa.Core.Reads;

// A followed match from one person's side: who they may be.
public sealed record FollowedMatch(Guid PossibleMatchId, Guid PersonId, Guid OtherPersonId);

// Which possible matches the reads follow: an open one whose two people have no other open one, since with several there is nothing
// to choose between them by.
public static class PossibleMatches
{
    // The followed matches by each of their two people, without those of a person the audience sees masked. The open ones are counted
    // before those are left out, so every reader has the same ones followed.
    public static async Task<IReadOnlyDictionary<Guid, FollowedMatch>> FollowedAsync(KapwaDbContext db, AudienceRules rules, CancellationToken ct)
    {
        var open = await db.PossibleMatches.AsNoTracking()
            .Where(m => m.Status == null)
            .Select(m => new { m.Id, m.FirstPersonId, m.SecondPersonId })
            .ToListAsync(ct);
        HashSet<Guid> single = [.. open.SelectMany(m => new[] { m.FirstPersonId, m.SecondPersonId }).CountBy(id => id).Where(c => c.Value == 1).Select(c => c.Key)];
        return open
            .Where(m => single.Contains(m.FirstPersonId) && single.Contains(m.SecondPersonId))
            .Where(m => !rules.IsMasked(m.FirstPersonId) && !rules.IsMasked(m.SecondPersonId))
            .SelectMany(m => new FollowedMatch[] { new(m.Id, m.FirstPersonId, m.SecondPersonId), new(m.Id, m.SecondPersonId, m.FirstPersonId) })
            .ToDictionary(m => m.PersonId);
    }

    // These people and everyone they may be, each once.
    public static Guid[] WithOthers(IReadOnlyDictionary<Guid, FollowedMatch> followed, IReadOnlyCollection<Guid> personIds) =>
        [.. personIds.Union(personIds.Select(id => followed.GetValueOrDefault(id)?.OtherPersonId).OfType<Guid>())];
}

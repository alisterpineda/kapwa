using Kapwa.Core.Model;
using Kapwa.Core.Reads;

using Microsoft.EntityFrameworkCore;

namespace Kapwa.Core.Services;

// Who in the tree a user may be, going by their account's full name: the people who have every word of it, as a whole word,
// in one of their own recorded names. Names that only a citation writes do not count, nor does whom anyone has chosen.
public sealed class SelfSuggestions(KapwaDbContext db, SearchService search, TimeProvider clock)
{
    private const int MaxPeople = 20;

    // Null when nobody is suggested. Anyone who has died is left out, as is anyone the audience sees masked. A user ID that
    // is no user's, such as that of a shared password's session, suggests nobody.
    public async Task<SelfSuggestionView?> ForAsync(AudienceRules rules, Guid userId, CancellationToken ct)
    {
        string? fullName = await db.Users.Where(u => u.Id == userId).Select(u => u.FullName).SingleOrDefaultAsync(ct);
        if (fullName is null)
        {
            return null;
        }

        // Two different words, in at least two of the parts between spaces, so that a hyphenated single name, a stray mark
        // or one word given twice does not count as two.
        string normalized = TextNormalizer.Normalize(fullName);
        HashSet<string> wanted = [.. TextNormalizer.Words(normalized)];
        if (wanted.Count < 2 || normalized.Split(' ').Count(part => TextNormalizer.Words(part).Length > 0) < 2)
        {
            return null;
        }

        // The database narrows to the names that hold each word, perhaps inside a longer one.
        var candidates = await NameSearch.Names(db, string.Join(' ', wanted))
            .Select(n => new { n.PersonId, n.SearchText })
            .ToListAsync(ct);
        ILookup<Guid, string[]> matches = candidates
            .Select(n => (n.PersonId, Words: TextNormalizer.Words(n.SearchText)))
            .Where(n => wanted.IsSubsetOf(n.Words))
            .ToLookup(n => n.PersonId, n => n.Words);
        if (matches.Count == 0)
        {
            return null;
        }

        Guid[] matched = [.. matches.Select(m => m.Key)];
        DateOnly today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
        Dictionary<Guid, LifeStatusView> statuses = await ReadQueries.LifeStatusesAsync(db, matched, today, ct);
        Guid[] suggested = [.. matched.Where(id =>
            statuses.TryGetValue(id, out LifeStatusView? status) && status.Status != LifeStatus.Deceased && !rules.IsMasked(id))];
        if (suggested.Length == 0)
        {
            return null;
        }

        // Exact names first: those with no word besides the account name's.
        Guid[] exact = [.. suggested.Where(id => matches[id].Any(name => name.All(wanted.Contains)))];
        Guid[] first = await search.ByFirstName(db.Persons.Where(p => suggested.Contains(p.Id)))
            .OrderByDescending(p => exact.Contains(p.Id))
            .ThenBy(p => p.SortKey)
            .ThenBy(p => p.Id)
            .Select(p => p.Id)
            .Take(MaxPeople)
            .ToArrayAsync(ct);
        return new SelfSuggestionView(suggested.Length, await search.HitsAsync(first, ct));
    }
}

using Kapwa.Core.Model;

namespace Kapwa.Core.Services;

// How a person query matches a name: every word of it must appear in that one name, in any order, also inside a longer word.
internal static class NameSearch
{
    // The words of a normalised text, each once.
    public static string[] Words(string normalized) => [.. normalized.Split(' ', StringSplitOptions.RemoveEmptyEntries).Distinct()];

    // The person names that hold every word of a normalised query.
    public static IQueryable<PersonName> Names(KapwaDbContext db, string normalized)
    {
        IQueryable<PersonName> names = db.PersonNames;
        foreach (string word in Words(normalized))
        {
            names = names.Where(n => n.SearchText.Contains(word));
        }

        return names;
    }

    // The same test on a name held in memory.
    public static bool Matches(string normalizedName, string normalized) =>
        Words(normalized).All(word => normalizedName.Contains(word, StringComparison.Ordinal));
}

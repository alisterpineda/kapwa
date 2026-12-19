using Kapwa.Core.Writes;

namespace Kapwa.Core.Services;

// How an edit that changes only what it names reads its values: a value given replaces the stored one, a value named in the clear
// list is emptied, and any other keeps what is stored. A value both given and named in clear is refused.
internal static class PatchValues
{
    // The names a clear list gives, each one the list may take.
    internal static HashSet<string> Cleared(IReadOnlyList<string>? clear, IReadOnlyList<string> accepted)
    {
        HashSet<string> cleared = new(StringComparer.Ordinal);
        foreach (string? name in clear ?? [])
        {
            if (name is null || !accepted.Contains(name, StringComparer.Ordinal))
            {
                throw new WriteRejectedException("invalid_value", $"{name} cannot be emptied; clear takes only: {string.Join(", ", accepted)}.");
            }

            cleared.Add(name);
        }

        return cleared;
    }

    internal static string? Overlay(string name, string? given, string? stored, HashSet<string> cleared) =>
        Cleared(name, given is not null, cleared) ? null : given ?? stored;

    internal static Guid? Overlay(string name, Guid? given, Guid? stored, HashSet<string> cleared) =>
        Cleared(name, given is not null, cleared) ? null : given ?? stored;

    // Checks the IDs a call changes and the IDs it removes against the rows their parent holds, before anything is written. An ID
    // listed twice, or both changed and removed, is invalid_value whatever the parent holds; only then is an ID that is not one of
    // the parent's record_not_found. what names the row ("holding") and parent what it belongs to ("source").
    internal static void CheckIds(IReadOnlyList<Guid> changed, IReadOnlyList<Guid> removed, Func<Guid, bool> stored, string what, string parent)
    {
        bool vowel = "aeiou".Contains(what[0], StringComparison.Ordinal);
        string a = vowel ? "an" : "a";
        string start = vowel ? "An" : "A";
        HashSet<Guid> changes = [];
        if (changed.Any(id => !changes.Add(id)))
        {
            throw new WriteRejectedException("invalid_value", $"{start} {what} is changed more than once.");
        }

        HashSet<Guid> removals = [];
        if (removed.Any(id => !removals.Add(id)))
        {
            throw new WriteRejectedException("invalid_value", $"{start} {what} is removed more than once.");
        }

        if (changes.Overlaps(removals))
        {
            throw new WriteRejectedException("invalid_value", $"{start} {what} is both changed and removed.");
        }

        if (!changed.All(stored))
        {
            throw new WriteRejectedException("record_not_found", $"{start} {what} to change is not {a} {what} of this {parent}.");
        }

        if (!removed.All(stored))
        {
            throw new WriteRejectedException("record_not_found", $"{start} {what} to remove is not {a} {what} of this {parent}.");
        }
    }

    private static bool Cleared(string name, bool given, HashSet<string> cleared)
    {
        if (!cleared.Contains(name))
        {
            return false;
        }

        return given ? throw new WriteRejectedException("invalid_value", $"{name} is both given and listed in clear.") : true;
    }
}

// The notes a change to a person or a place gives; null keeps what is stored, and notes listed in Clear empties them.
public sealed record NotesPatch(string? Notes = null, IReadOnlyList<string>? Clear = null);

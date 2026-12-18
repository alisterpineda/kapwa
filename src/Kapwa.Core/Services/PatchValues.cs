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

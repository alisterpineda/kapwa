namespace Kapwa.Core.Services;

internal static class MergedNotes
{
    // The notes of two records that become one: the kept record's, a blank line and the other's; equal notes are kept once.
    internal static string? Join(string? kept, string? merged) =>
        string.IsNullOrWhiteSpace(merged) || merged == kept ? kept
        : string.IsNullOrWhiteSpace(kept) ? merged
        : $"{kept}\n\n{merged}";
}

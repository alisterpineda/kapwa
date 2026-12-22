namespace Kapwa.Core.Writes;

// What a source holds of its own, written together: a write replaces all of them, so a null empties that one.
public sealed record SourceValues(string Title, string? Notes = null, string? Date = null, bool IsPrivate = false);

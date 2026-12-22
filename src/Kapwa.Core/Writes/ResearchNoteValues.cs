namespace Kapwa.Core.Writes;

// What a research note holds of its own, written together: a write replaces all of them, so a null empties that one.
public sealed record ResearchNoteValues(string Title, string? Text = null, string? Date = null, string? State = null, bool IsPrivate = false);

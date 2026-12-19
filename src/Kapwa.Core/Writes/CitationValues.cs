namespace Kapwa.Core.Writes;

// What a citation holds of its own, written together: a write replaces all four, so a null empties that one.
public sealed record CitationValues(string? Locator, string? Notes, string? Date, string? Transcription);

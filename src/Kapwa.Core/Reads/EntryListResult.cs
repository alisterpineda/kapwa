namespace Kapwa.Core.Reads;

public sealed record EntryListResult(IReadOnlyList<EntryListItem> Results, bool Truncated);

public sealed record EntryListItem(Guid CitationId, Guid SourceId, string? FolioSide, DateTimeOffset CreatedAt, UntrustedEntryListText Untrusted);

public sealed record UntrustedEntryListText(string SourceTitle, string? Book, string? Folio, string? EntryNumber, string? Film, string? ImageNumber, IReadOnlyList<string> Names);

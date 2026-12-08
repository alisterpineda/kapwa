namespace Kapwa.Core.Reads;

public sealed record CitationListResult(IReadOnlyList<CitationListItem> Results, bool Truncated);

public sealed record CitationListItem(Guid CitationId, Guid SourceId, string? FolioSide, DateTimeOffset CreatedAt, UntrustedCitationListText Untrusted);

public sealed record UntrustedCitationListText(string SourceTitle, string? Book, string? Folio, string? EntryNumber, string? Film, string? ImageNumber, IReadOnlyList<string> Names, string? Locator = null);
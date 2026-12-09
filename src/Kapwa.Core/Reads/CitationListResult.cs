namespace Kapwa.Core.Reads;

public sealed record CitationListResult(IReadOnlyList<CitationListItem> Results, bool Truncated);

public sealed record CitationListItem(Guid CitationId, Guid SourceId, DateTimeOffset CreatedAt, UntrustedCitationListText Untrusted);

public sealed record UntrustedCitationListText(string SourceTitle, string? Locator, IReadOnlyList<string> Names);
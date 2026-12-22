namespace Kapwa.Core.Reads;

public sealed record CitationListResult(IReadOnlyList<CitationListItem> Results, bool Truncated);

// PersonIds are the persons the citation's names are linked to; Date is its record date, its own else its source's. IsPrivate is
// true when the citation or its source is private.
public sealed record CitationListItem(Guid CitationId, Guid SourceId, DateTimeOffset CreatedAt, DateView? Date, IReadOnlyList<Guid> PersonIds, UntrustedCitationListText Untrusted, bool IsPrivate);

public sealed record UntrustedCitationListText(string SourceTitle, string? Locator, IReadOnlyList<string> Names);
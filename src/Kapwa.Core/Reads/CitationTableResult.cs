namespace Kapwa.Core.Reads;

// One page of the citations list and how many citations match in all.
public sealed record CitationTableResult(IReadOnlyList<CitationTableItem> Results, int Total, int Page, int PageSize);

// A citation as the list shows it. What the audience may not see is withheld: Date and ImageCount are null on a
// masked citation, and hidden people are left out of Names and NameCount. IsPrivate is true when the citation or its
// source is private.
public sealed record CitationTableItem(
    Guid Id,
    Guid SourceId,
    DateView? Date,
    int NameCount,
    int UnlinkedCount,
    int? ImageCount,
    DateTimeOffset AddedAt,
    UntrustedCitationTableText Untrusted,
    bool IsPrivate);

public sealed record UntrustedCitationTableText(string SourceTitle, string? Locator, IReadOnlyList<string> Names);

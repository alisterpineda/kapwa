namespace Kapwa.Core.Reads;

public sealed record IssueListResult(IReadOnlyList<IssueView> Results, int Total, int Page, int PageSize);

// Detail says which way the kind applies, such as names or backs; null where the kind has one form. Date and OtherDate are
// the two dates that contradict each other, as written.
public sealed record IssueView(
    string Key,
    string Kind,
    string Category,
    string? Detail,
    IssueRecordView Record,
    IReadOnlyList<Guid> PersonIds,
    string? FactType,
    string? Date,
    string? OtherDate,
    bool CanMakePrivate,
    UntrustedIssueText Untrusted);

// Type is person, place, source, citation, repository or research_note: the page the record opens on.
public sealed record IssueRecordView(string Type, Guid Id);

// People holds the names of PersonIds, in the same order.
public sealed record UntrustedIssueText(string? Record, string? Locator, IReadOnlyList<string> People);

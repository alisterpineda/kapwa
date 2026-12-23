namespace Kapwa.Core.Reads;

// CheckedAt is when the check that found the list began, null while none has ended since the server started. MayBeOutOfDate
// says that something written since may be missing from the list, or that no check has ended yet.
public sealed record IssueListResult(
    IReadOnlyList<IssueView> Results, int Total, int Page, int PageSize, DateTimeOffset? CheckedAt, bool MayBeOutOfDate);

// Detail says which way the kind applies, such as names or backs; null where the kind has one form. Date and OtherDate are
// the two dates that contradict each other, as written. Fingerprint stands for the values behind the issue: a dismissal sends
// it back, so that only what was read is dismissed.
public sealed record IssueView(
    string Key,
    string Fingerprint,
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

// An issue as it was read: which one, and the values it had then.
public sealed record ReadIssue(string? Key = null, string? Fingerprint = null);

namespace Kapwa.Core.Reads;

// CheckedAt is when the check that found the list began, null while none has ended since the server started. MayBeOutOfDate
// says that something written since may be missing from the list, or that no check has ended yet.
public sealed record IssueListResult(
    IReadOnlyList<IssueView> Results, int Total, int Page, int PageSize, DateTimeOffset? CheckedAt, bool MayBeOutOfDate);

// How many issues are open, and how many of those are privacy issues.
public sealed record IssueCounts(int Open, int OpenPrivacy);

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
    IReadOnlyList<IssueRecordView> Records,
    IReadOnlyList<Guid> PersonIds,
    string? FactType,
    string? Date,
    string? OtherDate,
    bool CanMakePrivate,
    UntrustedIssueText Untrusted);

// Records lists every record the issue involves, the one it is about first, and any of them can be of any type, such as
// fact or holding. An issue's own Record is one with a page: person, place, source, citation, repository or research_note.
public sealed record IssueRecordView(string Type, Guid Id);

// People holds the names of PersonIds and Records what the records are called, each in the same order.
public sealed record UntrustedIssueText(
    string? Record, string? Locator, IReadOnlyList<string> People, IReadOnlyList<UntrustedIssueRecord> Records);

// Title is a person's first name, a citation's source title, the title of another record with a page or an external ID's
// value, and Locator where in its source a citation sits. Both are null for a record with no name of its own.
public sealed record UntrustedIssueRecord(string? Title, string? Locator);

// An issue as it was read: which one, and the values it had then.
public sealed record ReadIssue(string? Key = null, string? Fingerprint = null);

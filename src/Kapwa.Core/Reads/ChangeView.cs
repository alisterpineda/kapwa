namespace Kapwa.Core.Reads;

// One save of tree records: when it was, whether it was the reader's own, whether it came through a connected app, and what it
// did, which is merged, added, removed or changed. Subject is the record with a page it is about, null when nothing it wrote
// belongs to one, and SubjectAdded and SubjectDeleted say whether the save created or deleted that record. Into is the record
// that a merge kept. Counts holds how many records of each type the save created, when it added, or deleted, when it removed.
public sealed record ChangeView(
    Guid BatchId,
    DateTimeOffset At,
    bool Yours,
    bool ThroughApp,
    string Action,
    NamedRecordView? Subject,
    bool SubjectAdded,
    bool SubjectDeleted,
    NamedRecordView? Into,
    IReadOnlyDictionary<string, int> Counts,
    UntrustedChangeText Untrusted);

// The user who made the save, or for whom an app did.
public sealed record UntrustedChangeText(string UserName);

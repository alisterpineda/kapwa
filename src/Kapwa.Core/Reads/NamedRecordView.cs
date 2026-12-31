namespace Kapwa.Core.Reads;

// A record by its type and ID.
public sealed record RecordRef(string Type, Guid Id);

// A record with a page, as a list that leads to it names it. Life is a person's dates and State a memo's state; each is null
// for every other type. Deleted says that the record is no longer there, which only the latest changes name.
public record NamedRecordView(
    string Type, Guid Id, LifeDatesView? Life, string? State, bool Deleted, UntrustedRecordName Untrusted);

// Title is a person's first name, a citation's source title, the title of another record with a page or an external ID's
// value, and Locator where in its source a citation sits. Both are null for a record with no name of its own.
public sealed record UntrustedRecordName(string? Title, string? Locator);

// A record the reader opened, and when they last did.
public sealed record OpenedRecordView : NamedRecordView
{
    public OpenedRecordView(NamedRecordView record, DateTimeOffset openedAt)
        : base(record) => OpenedAt = openedAt;

    public DateTimeOffset OpenedAt { get; }
}

// A record asked for by ID. From holds the IDs asked for that lead to it: its own, and those of records merged into it.
public sealed record AskedRecordView : NamedRecordView
{
    public AskedRecordView(NamedRecordView record, IReadOnlyList<Guid> from)
        : base(record) => From = from;

    public IReadOnlyList<Guid> From { get; }
}

namespace Kapwa.Core.Model;

// An issue the last check found. It is derived: emptying the table and checking again gives the same issues, under new IDs.
public class StoredIssue
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    // What tells one issue from another, the same at every check. A dismissal matches it.
    public required string Key { get; set; }

    public required string Kind { get; set; }

    public required string Fingerprint { get; set; }

    public required string RecordType { get; set; }

    public Guid RecordId { get; set; }

    public string? Detail { get; set; }

    public string? FactType { get; set; }

    public string? Date { get; set; }

    public string? OtherDate { get; set; }

    public List<StoredIssueRecord> Records { get; set; } = [];
}

// One record an issue involves, the record it is about included, in the order the issue names them.
public class StoredIssueRecord
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public required Guid IssueId { get; set; }

    public int Position { get; set; }

    public required string Type { get; set; }

    public Guid RecordId { get; set; }
}

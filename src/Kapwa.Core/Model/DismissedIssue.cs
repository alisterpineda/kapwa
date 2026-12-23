namespace Kapwa.Core.Model;

// An issue a user set aside. The stored issues are derived and can be rebuilt at any time, so the dismissal is kept apart
// from them; it holds only while the values behind the issue keep the fingerprint it was dismissed with.
public class DismissedIssue : TreeRecord
{
    public required string Kind { get; set; }

    // Says which issue of the kind it is, the same on every check.
    public required string Key { get; set; }

    // A SHA-256 in hex of the values behind the issue.
    public required string Fingerprint { get; set; }
}

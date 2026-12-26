namespace Kapwa.Core.Model;

// A password that opens the tree with a role and no account. It is no tree record, so it is not soft-deleted, and it is
// not audited either: an audit entry holds every column of a row and can never be changed, so the password would stay
// there after it was deleted.
public sealed class SharedPassword
{
    public const int NameMaxLength = 100;

    public Guid Id { get; set; } = Guid.CreateVersion7();

    public required string Name { get; set; }

    public UserRole Role { get; set; }

    // The password, encrypted with the instance's data protection keys.
    public required string ProtectedPassword { get; set; }

    // New each time the password changes. A session carries the stamp it was opened with and ends when they differ.
    public Guid Stamp { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}

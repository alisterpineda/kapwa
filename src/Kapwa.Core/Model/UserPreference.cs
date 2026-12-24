namespace Kapwa.Core.Model;

// One area of a user's preferences, its values as JSON. It is no tree record, so it is neither audited nor soft-deleted.
public sealed class UserPreference
{
    public Guid UserId { get; set; }

    public required string Key { get; set; }

    public required string Value { get; set; }
}

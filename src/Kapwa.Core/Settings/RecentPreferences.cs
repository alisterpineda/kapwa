namespace Kapwa.Core.Settings;

// The records the user last opened, for the home page to lead back to.
public sealed class RecentPreferences : IPreferencesArea
{
    public static string Key => "recent";

    // Newest first, each as it was opened: it may since have been merged into another or deleted.
    public List<OpenedRecord> Records { get; set; } = [];
}

// A record with a page, and when the user last opened it.
public sealed record OpenedRecord(string Type, Guid Id, DateTimeOffset OpenedAt);

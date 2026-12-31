using Kapwa.Core.Reads;

namespace Kapwa.Core.Settings;

// The records the user keeps at hand.
public sealed class PinPreferences : IPreferencesArea
{
    public static string Key => "pins";

    // Newest first, each as it was pinned: it may since have been merged into another or deleted.
    public List<RecordRef> Records { get; set; } = [];
}

namespace Kapwa.Core.Settings;

// Who the user is in the tree.
public sealed class SelfPreferences : IPreferencesArea
{
    public static string Key => "self";

    // The person as chosen, who may since have been merged into another or deleted. Null while no one is chosen.
    public Guid? PersonId { get; set; }
}

namespace Kapwa.Core.Settings;

// What an admin has set for everyone's home page.
public sealed class HomeSettings : ISettingsArea
{
    public static string Key => "home";

    // The person whose family the home page starts from, as chosen, who may since have been merged into another or deleted.
    // Null while no one is chosen.
    public Guid? StartingPersonId { get; set; }
}

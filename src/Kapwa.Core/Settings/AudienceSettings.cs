using Kapwa.Core.Writes;

namespace Kapwa.Core.Settings;

// How living people show to one audience. The initialisers are the Surname only preset at Visible with source files on.
public sealed class AudienceSettings
{
    public const string Visible = "visible";
    public const string Masked = "masked";
    public const string Hidden = "hidden";
    public const string Full = "full";
    public const string Initial = "initial";

    public static readonly IReadOnlyList<string> Levels = [Visible, Masked, Hidden];
    public static readonly IReadOnlyList<string> NameForms = [Full, Initial, Hidden];

    public string Level { get; set; } = Visible;
    public string GivenName { get; set; } = Hidden;
    public string Surname { get; set; } = Full;
    public bool Facts { get; set; }
    public bool Relationships { get; set; } = true;
    public bool Photo { get; set; }
    public bool Notes { get; set; }
    public bool ExternalIds { get; set; }
    public bool CitationsInFull { get; set; }
    public bool SourceFiles { get; set; } = true;

    // Refuses a term the settings do not have.
    public void Check()
    {
        TreeWrites.CheckMember(Level, Levels, "invalid_value", "The level");
        TreeWrites.CheckMember(GivenName, NameForms, "invalid_value", "The given name form");
        TreeWrites.CheckMember(Surname, NameForms, "invalid_value", "The surname form");
    }
}

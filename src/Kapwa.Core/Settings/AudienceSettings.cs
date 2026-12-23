using Kapwa.Core.Writes;

namespace Kapwa.Core.Settings;

// How living people show to one audience: in full or masked, and whether it reads source files.
public sealed class AudienceSettings
{
    public const string Visible = "visible";
    public const string Masked = "masked";

    public static readonly IReadOnlyList<string> Levels = [Visible, Masked];

    private string level = Visible;

    // A stored or sent "hidden" is masked.
    public string Level
    {
        get => level;
        set => level = value == "hidden" ? Masked : value;
    }

    public bool SourceFiles { get; set; } = true;

    // Refuses a level the settings do not have.
    public void Check() => TreeWrites.CheckMember(Level, Levels, "invalid_value", "The level");
}

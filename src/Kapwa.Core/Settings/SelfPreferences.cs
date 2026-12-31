using System.Text.Json.Serialization;

namespace Kapwa.Core.Settings;

// Who the user is in the tree.
public sealed class SelfPreferences : IPreferencesArea
{
    public SelfPreferences()
    {
    }

    // What is stored without homeCardClosed is a choice made, or cleared, before the home page asked, so it reads as closed.
    [JsonConstructor]
    public SelfPreferences(Guid? personId, bool homeCardClosed = true)
    {
        PersonId = personId;
        HomeCardClosed = homeCardClosed;
    }

    public static string Key => "self";

    // The person as chosen, who may since have been merged into another or deleted. Null while no one is chosen.
    public Guid? PersonId { get; set; }

    // Whether the home page's family widget need not ask the user who they are again: they have chosen someone or nobody, or
    // closed the question.
    public bool HomeCardClosed { get; set; }
}

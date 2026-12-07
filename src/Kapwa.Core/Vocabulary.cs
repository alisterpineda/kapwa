namespace Kapwa.Core;

public static class Vocabulary
{
    public const string Baptism = "baptism";

    public const string Birth = "birth";

    public const string Adopted = "adopted";

    public const string Marriage = "marriage";

    public const string Residence = "residence";

    public const string MaritalStatus = "marital_status";

    public const string Occupation = "occupation";

    public const string Death = "death";

    public const string Burial = "burial";

    public const string Event = "event";

    public const string State = "state";

    public const string Spouse = "spouse";

    public const string Subject = "subject";

    public const string Gregorian = "gregorian";

    public const string Exact = "exact";

    public const string About = "about";

    public const string Before = "before";

    public const string After = "after";

    public const string Between = "between";

    public const string Given = "given";

    public const string Middle = "middle";

    public const string SurnamePrefix = "surname_prefix";

    public const string PaternalSurname = "paternal_surname";

    public const string MaternalSurname = "maternal_surname";

    public const string MarriedSurname = "married_surname";

    public const string Legitimacy = "legitimacy";

    public const string ParentChild = "parent_child";

    public const string Child = "child";

    public const string Parent = "parent";

    public const string Unknown = "unknown";

    public const string Deceased = "deceased";

    public const string Proven = "proven";
    public const string Disproven = "disproven";
    public const string Male = "male";
    public const string Female = "female";

    public const string Fact = "fact";

    public const string Relationship = "relationship";

    // The boxes a fact type uses, named as the web app names them.
    public const string ValueBox = "value";

    // Whether a fact type is about each person on its own, or about a pair of people together.
    public const string Each = "each";

    public const string Pair = "pair";

    public static IReadOnlyList<string> FactKinds { get; } = [Event, State];

    public static IReadOnlyList<string> MaritalStatuses { get; } = ["single", "married", "widowed", "separated", "divorced"];

    private static readonly string[] EventBoxes = ["dateAsWritten", "date", "placeAsWritten", "place"];

    private static readonly string[] ValueAndDateBoxes = [ValueBox, "date"];

    // One definition per fact type: the one place to add a fact type. The type lists below are read from it, in this order.
    public static IReadOnlyList<FactTypeDefinition> FactTypeDefinitions { get; } =
    [
        new(Baptism, Event, EventBoxes, null, null, Each, Child),
        new(Birth, Event, EventBoxes, null, null, Each, Child),
        new(Legitimacy, State, ValueAndDateBoxes, "Legitimacy", null, Each, Child),
        new(Marriage, Event, EventBoxes, null, null, Pair, Spouse),
        new(Residence, State, ["placeAsWritten", "place", "date"], null, null, Each, Subject),
        new(MaritalStatus, State, ValueAndDateBoxes, "Status", MaritalStatuses, Each, Subject),
        new(Occupation, State, ValueAndDateBoxes, "Occupation", null, Each, Subject),
        new(Death, Event, [ValueBox, .. EventBoxes], "Cause", null, Each, Subject),
        new(Burial, Event, EventBoxes, null, null, Each, Subject),
    ];

    public static IReadOnlyList<string> FactTypes { get; } = [.. FactTypeDefinitions.Select(d => d.Type)];

    public static IReadOnlyList<string> EventFactTypes { get; } = [.. FactTypeDefinitions.Where(d => d.Kind == Event).Select(d => d.Type)];

    public static IReadOnlyList<string> StateFactTypes { get; } = [.. FactTypeDefinitions.Where(d => d.Kind == State).Select(d => d.Type)];

    // The definition of a fact type, or null for a type the vocabulary does not hold.
    public static FactTypeDefinition? FactTypeDefinitionOf(string type) => FactTypeDefinitions.FirstOrDefault(d => d.Type == type);

    // The type and the status a relationship takes when whoever creates it gives none.
    public const string DefaultRelationshipType = Birth;

    public const string DefaultRelationshipStatus = Proven;

    // Whether a fact type records something that happened (event) or something that held for a while (state).
    public static string FactKindOf(string type) => FactTypeDefinitionOf(type)?.Kind ?? State;

    public static IReadOnlyList<string> Roles { get; } = [Child, Parent, Spouse, Subject];

    public static IReadOnlyList<string> Sexes { get; } = [Male, Female, Unknown, "other"];

    public static IReadOnlyList<string> LivingStatuses { get; } = ["living", Deceased, Unknown];

    public static IReadOnlyList<string> RelationshipTypes { get; } = [Birth, Adopted, "foster", "step", "guardian", Unknown];

    public static IReadOnlyList<string> RelationshipStatuses { get; } = [Proven, "challenged", Disproven];

    public static IReadOnlyList<string> FolioSides { get; } = ["recto", "verso"];

    public static IReadOnlyList<string> NamePartTypes { get; } =
        ["title", Given, Middle, SurnamePrefix, PaternalSurname, MaternalSurname, MarriedSurname, "suffix", "nickname"];

    // The parts a name sorts by: the surname parts first, then the given ones.
    public static IReadOnlyList<string> SurnamePartTypes { get; } = [SurnamePrefix, PaternalSurname, MaternalSurname, MarriedSurname];

    public static IReadOnlyList<string> GivenPartTypes { get; } = [Given, Middle];

    public static IReadOnlyList<string> DateQualifiers { get; } = [Exact, About, Before, After, Between];

    public static IReadOnlyList<string> Calendars { get; } = [Gregorian];

    public static IReadOnlyList<string> ExternalIdSystems { get; } = ["familysearch"];

    public static IReadOnlyList<string> SearchKinds { get; } = ["person", "place", "source", "repository"];
}

// What a fact type is: its kind, the boxes it uses, what its value is called and the terms it takes (null for free text),
// whether it is about each person or a pair, and the role a person takes in it.
public sealed record FactTypeDefinition(
    string Type, string Kind, IReadOnlyList<string> Boxes, string? ValueLabel, IReadOnlyList<string>? ValueTerms, string People, string Role)
{
    public bool TakesValue => Boxes.Contains(Vocabulary.ValueBox);
}
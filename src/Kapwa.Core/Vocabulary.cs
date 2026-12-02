namespace Kapwa.Core;

public static class Vocabulary
{
    public const string Baptism = "baptism";

    public const string Birth = "birth";

    public const string Marriage = "marriage";

    public const string Residence = "residence";

    public const string MaritalStatus = "marital_status";

    public const string Occupation = "occupation";

    public const string Death = "death";

    public const string Burial = "burial";

    public const string Event = "event";

    public const string State = "state";

    public const string Couple = "couple";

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

    public const string Godparent = "godparent";

    public const string Officiant = "officiant";

    public const string Witness = "witness";

    public const string Primary = "primary";

    public const string Secondary = "secondary";

    public const string Undetermined = "undetermined";

    public const string Unknown = "unknown";

    public const string Deceased = "deceased";

    public const string Proven = "proven";
    public const string Disproven = "disproven";
    public const string Male = "male";
    public const string Female = "female";

    public const string Asserted = "asserted";

    public const string Rejected = "rejected";

    public const string Supports = "supports";

    public const string Contradicts = "contradicts";

    public const string Fact = "fact";

    public const string Relationship = "relationship";

    public static IReadOnlyList<string> ClaimTypes { get; } = [Baptism, Birth, Legitimacy, ParentChild, Marriage, Residence, Couple];

    public static IReadOnlyList<string> FactTypes { get; } = [Baptism, Birth, Legitimacy, Marriage, Residence, MaritalStatus, Occupation, Death, Burial];

    public static IReadOnlyList<string> EventFactTypes { get; } = [Baptism, Birth, Marriage, Death, Burial];

    public static IReadOnlyList<string> StateFactTypes { get; } = [Legitimacy, Residence, MaritalStatus, Occupation];

    public static IReadOnlyList<string> FactKinds { get; } = [Event, State];

    public static IReadOnlyList<string> MaritalStatuses { get; } = ["single", "married", "widowed", "separated", "divorced"];

    // The type and the status a relationship takes when whoever creates it gives none. A couple has no status.
    public static string DefaultRelationshipType(string kind) => kind == Couple ? Marriage : Birth;

    public static string? DefaultRelationshipStatus(string kind) => kind == Couple ? null : Proven;

    // Whether a fact type records something that happened (event) or something that held for a while (state).
    public static string FactKindOf(string type) => EventFactTypes.Contains(type) ? Event : State;

    public static IReadOnlyList<string> Roles { get; } = [Child, Parent, Godparent, Officiant, Witness, Spouse, Subject];

    public static IReadOnlyList<string> InformationQualities { get; } = [Primary, Secondary, Undetermined];

    public static IReadOnlyList<string> Sexes { get; } = [Male, Female, Unknown, "other"];

    public static IReadOnlyList<string> LivingStatuses { get; } = ["living", Deceased, Unknown];

    public static IReadOnlyList<string> RelationshipKinds { get; } = [ParentChild, Couple];

    public static IReadOnlyList<string> RelationshipTypes { get; } = [Birth, "adopted", "foster", "step", "guardian", Unknown];

    public static IReadOnlyList<string> RelationshipStatuses { get; } = [Proven, "challenged", Disproven];

    public static IReadOnlyList<string> Confidences { get; } = ["low", "medium", "high"];

    public static IReadOnlyList<string> IdentityLinkStatuses { get; } = [Asserted, Rejected];

    public static IReadOnlyList<string> Stances { get; } = [Supports, Contradicts];

    public static IReadOnlyList<string> SupportTargetTypes { get; } = [Fact, Relationship];

    public static IReadOnlyList<string> FolioSides { get; } = ["recto", "verso"];

    public static IReadOnlyList<string> CoupleTypes { get; } = [Marriage, Unknown];

    // The types a relationship of the given kind may take.
    public static IReadOnlyList<string> RelationshipTypesOf(string kind) => kind == Couple ? CoupleTypes : RelationshipTypes;

    public static IReadOnlyList<string> NamePartTypes { get; } =
        ["title", Given, Middle, SurnamePrefix, PaternalSurname, MaternalSurname, MarriedSurname, "suffix", "nickname"];

    // The parts a name sorts by: the surname parts first, then the given ones.
    public static IReadOnlyList<string> SurnamePartTypes { get; } = [SurnamePrefix, PaternalSurname, MaternalSurname, MarriedSurname];

    public static IReadOnlyList<string> GivenPartTypes { get; } = [Given, Middle];

    public static IReadOnlyList<string> DateQualifiers { get; } = [Exact, About, Before, After, Between];

    public static IReadOnlyList<string> Calendars { get; } = [Gregorian];

    public static IReadOnlyList<string> ExternalIdSystems { get; } = ["familysearch"];

    public static IReadOnlyList<string> SearchKinds { get; } = ["person", "place", "source"];
}
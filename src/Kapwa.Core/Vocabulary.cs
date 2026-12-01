namespace Kapwa.Core;

public static class Vocabulary
{
    public const string Baptism = "baptism";

    public const string Birth = "birth";

    public const string Marriage = "marriage";

    public const string Residence = "residence";

    public const string Couple = "couple";

    public const string Spouse = "spouse";

    public const string Subject = "subject";

    public const string Gregorian = "gregorian";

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

    public const string Asserted = "asserted";

    public const string Rejected = "rejected";

    public const string Supports = "supports";

    public const string Contradicts = "contradicts";

    public const string Fact = "fact";

    public const string Relationship = "relationship";

    public static IReadOnlyList<string> ClaimTypes { get; } = [Baptism, Birth, Legitimacy, ParentChild, Marriage, Residence, Couple];

    public static IReadOnlyList<string> FactTypes { get; } = [Baptism, Birth, Legitimacy, Marriage, Residence];

    public static IReadOnlyList<string> Roles { get; } = [Child, Parent, Godparent, Officiant, Witness, Spouse, Subject];

    public static IReadOnlyList<string> InformationQualities { get; } = [Primary, Secondary, Undetermined];

    public static IReadOnlyList<string> Sexes { get; } = ["male", "female", Unknown, "other"];

    public static IReadOnlyList<string> LivingStatuses { get; } = ["living", Deceased, Unknown];

    public static IReadOnlyList<string> RelationshipKinds { get; } = [ParentChild, Couple];

    public static IReadOnlyList<string> RelationshipTypes { get; } = [Birth, "adopted", "foster", "step", "guardian", Unknown];

    public static IReadOnlyList<string> RelationshipStatuses { get; } = [Proven, "challenged", "disproven"];

    public static IReadOnlyList<string> Confidences { get; } = ["low", "medium", "high"];

    public static IReadOnlyList<string> IdentityLinkStatuses { get; } = [Asserted, Rejected];

    public static IReadOnlyList<string> Stances { get; } = [Supports, Contradicts];

    public static IReadOnlyList<string> SupportTargetTypes { get; } = [Fact, Relationship];

    public static IReadOnlyList<string> FolioSides { get; } = ["recto", "verso"];

    public static IReadOnlyList<string> CoupleTypes { get; } = [Marriage, Unknown];

    public static IReadOnlyList<string> NamePartTypes { get; } =
        ["title", "given", "middle", "surname_prefix", "paternal_surname", "maternal_surname", "married_surname", "suffix", "nickname"];

    public static IReadOnlyList<string> DateQualifiers { get; } = ["exact", "about", "before", "after", "between"];

    public static IReadOnlyList<string> Calendars { get; } = [Gregorian];

    public static IReadOnlyList<string> ExternalIdSystems { get; } = ["familysearch"];

    public static IReadOnlyList<string> SearchKinds { get; } = ["person", "place", "source"];
}
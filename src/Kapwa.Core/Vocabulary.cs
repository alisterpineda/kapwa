namespace Kapwa.Core;

public static class Vocabulary
{
    public const string Baptism = "baptism";

    public const string Birth = "birth";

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

    public static IReadOnlyList<string> ClaimTypes { get; } = [Baptism, Birth, Legitimacy, ParentChild];

    public static IReadOnlyList<string> FactTypes { get; } = [Baptism, Birth, Legitimacy];

    public static IReadOnlyList<string> Roles { get; } = [Child, Parent, Godparent, Officiant, Witness];

    public static IReadOnlyList<string> InformationQualities { get; } = [Primary, Secondary, Undetermined];

    public static IReadOnlyList<string> Sexes { get; } = ["male", "female", Unknown, "other"];

    public static IReadOnlyList<string> LivingStatuses { get; } = ["living", Deceased, Unknown];

    public static IReadOnlyList<string> RelationshipKinds { get; } = [ParentChild];

    public static IReadOnlyList<string> RelationshipTypes { get; } = [Birth, "adopted", "foster", "step", "guardian", Unknown];

    public static IReadOnlyList<string> RelationshipStatuses { get; } = [Proven, "challenged", "disproven"];

    public static IReadOnlyList<string> Confidences { get; } = ["low", "medium", "high"];

    public static IReadOnlyList<string> IdentityLinkStatuses { get; } = [Asserted, Rejected];

    public static IReadOnlyList<string> Stances { get; } = [Supports, Contradicts];

    public static IReadOnlyList<string> SupportTargetTypes { get; } = [Fact, Relationship];

    public static IReadOnlyList<string> FolioSides { get; } = ["recto", "verso"];
}
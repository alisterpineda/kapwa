namespace Kapwa.Core.Reads;

public sealed record PedigreeView(Guid RootPersonId, IReadOnlyList<PedigreeSlotView> Slots);

// ParentsBeyond is set on a slot of the last generation read when the person has a parent the chart would draw.
// PhotoKey names the person's photo, read at /api/persons/{id}/photo/{key}; null when they have none or it is withheld.
// Siblings counts the other people the tree draws the same parents for by recorded relationships, never through a
// possible match, which the siblings read lists.
// ThroughMatch is set on a parent the person below them has only if they are someone else, and says who.
public sealed record PedigreeSlotView(
    long Number, Guid PersonId, string Sex, int MoreParents, UntrustedName Untrusted,
    LifeDatesView? Life = null, UntrustedPlaceName? BirthPlace = null,
    bool ParentsBeyond = false, string? PhotoKey = null, int Siblings = 0,
    PossibleMatchPersonView? ThroughMatch = null);

// The person of a followed possible match whose parents or families the tree draws for the other.
public sealed record PossibleMatchPersonView(Guid PossibleMatchId, Guid PersonId, UntrustedName Untrusted);

// A person with their siblings in the tree, as Siblings on a pedigree slot counts them: Children holds them all, the
// person included, in the order siblings are listed. A person with no recorded parent the tree draws is there alone.
public sealed record TreeSiblingsView(Guid PersonId, IReadOnlyList<TreePersonView> Children);

// A person as a box in the tree shows them. PhotoKey is as on a pedigree slot.
public sealed record TreePersonView(
    Guid PersonId, string Sex, UntrustedName Untrusted,
    LifeDatesView? Life = null, UntrustedPlaceName? BirthPlace = null,
    string? PhotoKey = null);

public sealed record DescendantsView(Guid RootPersonId, DescendantView Root);

// A person on the descendants side, with their families when the read went below them. ChildrenBeyond is set on a
// person of the last generation read who has a child the walk would follow.
public sealed record DescendantView(TreePersonView Person, IReadOnlyList<DescentFamilyView> Families, bool ChildrenBeyond);

// One of a person's families: Kind is couple (CoParents holds the other person of the couple, and Couple says how it
// began and ended), coParents (other parents the person forms no couple with) or unrecorded (children whose other
// parent is not recorded, CoParents empty). ThroughMatch is set on a family that is the person's only if they are someone
// else, and says whose it is.
public sealed record DescentFamilyView(
    string Kind, IReadOnlyList<TreePersonView> CoParents, IReadOnlyList<DescendantView> Children, DescentCoupleView? Couple = null,
    PossibleMatchPersonView? ThroughMatch = null);

// A couple family's tie, as Couples.Of works it out: spouse or partner, and its marks in date order.
public sealed record DescentCoupleView(string Relation, IReadOnlyList<CoupleMarkView> Marks);

namespace Kapwa.Core.Reads;

public sealed record PedigreeView(Guid RootPersonId, IReadOnlyList<PedigreeSlotView> Slots);

// ParentsBeyond is set on a slot of the last generation read when the person has a parent the chart would draw.
// PhotoKey names the person's photo, read at /api/persons/{id}/photo/{key}; null when they have none or it is withheld.
// Siblings counts the other people the tree draws the same parents for, which the siblings read lists.
// OtherChildren counts, for an ancestor, their children beyond the child they are drawn above and that child's siblings.
public sealed record PedigreeSlotView(
    long Number, Guid PersonId, string Sex, int MoreParents, UntrustedName Untrusted,
    LifeDatesView? Life = null, UntrustedPlaceName? BirthPlace = null, int FactsAndRelationships = 0, int Cited = 0,
    bool ParentsBeyond = false, string? PhotoKey = null, int Siblings = 0, int OtherChildren = 0);

// A person with their siblings in the tree, the other people the tree draws the same parents for: Children holds them
// all, the person included, in the order siblings are listed. A person the tree draws no parents for is there alone.
public sealed record TreeSiblingsView(Guid PersonId, IReadOnlyList<TreePersonView> Children);

// A person as a box in the tree shows them. PhotoKey is as on a pedigree slot.
public sealed record TreePersonView(
    Guid PersonId, string Sex, UntrustedName Untrusted,
    LifeDatesView? Life = null, UntrustedPlaceName? BirthPlace = null, int FactsAndRelationships = 0, int Cited = 0,
    string? PhotoKey = null);

public sealed record DescendantsView(Guid RootPersonId, DescendantView Root);

// A person on the descendants side, with their families when the read went below them. ChildrenBeyond is set on a
// person of the last generation read who has a child the walk would follow.
public sealed record DescendantView(TreePersonView Person, IReadOnlyList<DescentFamilyView> Families, bool ChildrenBeyond);

// One of a person's families: Kind is couple (CoParents holds the other person of the couple, and Couple says how it
// began and ended), coParents (other parents the person forms no couple with) or unrecorded (children whose other
// parent is not recorded, CoParents empty).
public sealed record DescentFamilyView(string Kind, IReadOnlyList<TreePersonView> CoParents, IReadOnlyList<DescendantView> Children, DescentCoupleView? Couple = null);

// A couple family's tie, as Couples.Of works it out: spouse or partner, and its marks in date order.
public sealed record DescentCoupleView(string Relation, IReadOnlyList<CoupleMarkView> Marks);

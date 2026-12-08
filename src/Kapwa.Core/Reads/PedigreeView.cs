namespace Kapwa.Core.Reads;

public sealed record PedigreeView(Guid RootPersonId, IReadOnlyList<PedigreeSlotView> Slots);

// ParentsBeyond is set on a slot of the last generation read when the person has a parent the chart would draw.
public sealed record PedigreeSlotView(
    long Number, Guid PersonId, string Sex, int MoreParents, UntrustedName Untrusted,
    LifeDatesView? Life = null, UntrustedPlaceName? BirthPlace = null, int Conclusions = 0, int Cited = 0,
    bool ParentsBeyond = false);

// A person as a box in the tree shows them.
public sealed record TreePersonView(
    Guid PersonId, string Sex, UntrustedName Untrusted,
    LifeDatesView? Life = null, UntrustedPlaceName? BirthPlace = null, int Conclusions = 0, int Cited = 0);

public sealed record DescendantsView(Guid RootPersonId, DescendantView Root);

// A person on the descendants side, with their families when the read went below them. ChildrenBeyond is set on a
// person of the last generation read who has a child the walk would follow.
public sealed record DescendantView(TreePersonView Person, IReadOnlyList<DescentFamilyView> Families, bool ChildrenBeyond);

// One of a person's families: Kind is marriage (CoParents holds the spouse), coParents (other parents the person has
// no marriage with) or unrecorded (children whose other parent is not recorded, CoParents empty).
public sealed record DescentFamilyView(string Kind, IReadOnlyList<TreePersonView> CoParents, IReadOnlyList<DescendantView> Children);

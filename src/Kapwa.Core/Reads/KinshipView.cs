namespace Kapwa.Core.Reads;

// How two people are related: each way by the connections, the closest first, and More, how many further ones are left out.
// People holds everyone the connections name, and the two themselves.
public sealed record KinshipView(
    Guid PersonId, Guid OtherPersonId, IReadOnlyList<RelatedPersonView> People, IReadOnlyList<KinshipConnectionView> Connections, int More);

// Kin is what the other person is to the person: "great-uncle's wife".
public sealed record KinshipConnectionView(
    string Kin, IReadOnlyList<Guid> AncestorIds, IReadOnlyList<KinshipStepView> ToPerson, IReadOnlyList<KinshipStepView> ToOther, KinshipCoupleView? Couple);

public sealed record KinshipStepView(Guid PersonId, IReadOnlyList<KinshipLinkView> Links);

public sealed record KinshipLinkView(Guid RelationshipId, Guid ParentPersonId, string RelationshipType, string? Status, bool Unsourced);

// The couple at one end. Side is person or other, whichever of the two is in it, and PartnerPersonId is who the steps lead to there.
// Child is the child two co-parents share, null for spouses and partners.
public sealed record KinshipCoupleView(string Side, Guid PartnerPersonId, string Relation, bool Ended, bool Unsourced, KinshipStepView? Child);

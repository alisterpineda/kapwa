namespace Kapwa.Core.Reads;

// How two people are related: each way by the connections, the closest first, and More, how many further ones are left out.
// People holds everyone the connections name, and the two themselves. Couples are all the couples recorded among them, whether or not a connection runs through one.
public sealed record KinshipView(
    Guid PersonId, Guid OtherPersonId, IReadOnlyList<KinshipPersonView> People, IReadOnlyList<KinshipConnectionView> Connections,
    IReadOnlyList<KinshipPartnersView> Couples, int More);

// PhotoKey is as on a person's box in the tree.
public sealed record KinshipPersonView(Guid PersonId, string Sex, UntrustedName Untrusted, LifeDatesView? Life = null, string? PhotoKey = null);

// Two people who form a couple, each once, with their latest one when they have formed several.
public sealed record KinshipPartnersView(Guid PersonId, Guid PartnerPersonId, string Relation, bool Ended, bool Unsourced);

// Kin is what the other person is to the person: "great-uncle's wife". KinOf says the same of everyone else the connection names.
// Shared is null unless both have steps and no couple joins them.
public sealed record KinshipConnectionView(
    string Kin, IReadOnlyList<Guid> AncestorIds, IReadOnlyList<KinshipStepView> ToPerson, IReadOnlyList<KinshipStepView> ToOther, KinshipCoupleView? Couple,
    IReadOnlyDictionary<Guid, string> KinOf, KinshipSharedView? Shared);

// What the ancestors two people share are to each of them, one word for them all: "grandparents".
public sealed record KinshipSharedView(string ToPerson, string ToOther);

public sealed record KinshipStepView(Guid PersonId, IReadOnlyList<KinshipLinkView> Links);

public sealed record KinshipLinkView(Guid RelationshipId, Guid ParentPersonId, string RelationshipType, string? Status, bool Unsourced);

// The couple at one end. Side is person or other, whichever of the two is in it, and PartnerPersonId is who the steps lead to there.
// Children are those two co-parents share, by birth date with the undated last; empty for spouses and partners.
public sealed record KinshipCoupleView(string Side, Guid PartnerPersonId, string Relation, bool Ended, bool Unsourced, IReadOnlyList<KinshipStepView> Children);

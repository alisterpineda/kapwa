namespace Kapwa.Core.Reads;

// How two people are related: each way by the connections, the closest first, and More, how many further ones are left out. Those that hold only
// if the people of a possible match are the same come after all the others.
// People holds everyone the connections name, the two themselves and both people of each possible match. Couples are all the couples recorded among
// those on a connection, whether or not one runs through them, and those a connection takes from the other person of a possible match.
// PossibleMatches are those the connections rest on, each once, and an open one between the two themselves, followed or not.
public sealed record KinshipView(
    Guid PersonId, Guid OtherPersonId, IReadOnlyList<KinshipPersonView> People, IReadOnlyList<KinshipConnectionView> Connections,
    IReadOnlyList<KinshipPartnersView> Couples, IReadOnlyList<KinshipPossibleMatchView> PossibleMatches, int More);

// A possible match that a connection rests on, or that joins the two compared. PersonId is the one shown on the first connection that
// rests on it, or the first of the two compared; another connection may show the other.
public sealed record KinshipPossibleMatchView(Guid PossibleMatchId, Guid PersonId, Guid OtherPersonId);

// PhotoKey is as on a person's box in the tree.
public sealed record KinshipPersonView(Guid PersonId, string Sex, UntrustedName Untrusted, LifeDatesView? Life = null, string? PhotoKey = null);

// Two people who form a couple, each once, with their latest one when they have formed several.
public sealed record KinshipPartnersView(Guid PersonId, Guid PartnerPersonId, string Relation, bool Ended, bool Unsourced);

// Kin is what the other person is to the person: "great-uncle's wife". KinOf says the same of everyone else the connection names.
// Shared is null unless both have steps and no couple joins them. PossibleMatchIds are the matches it rests on, empty when it holds by what is recorded.
// It needs them all but those also in AlternativeMatchIds, of which it needs at least one, though one alone may not be enough.
public sealed record KinshipConnectionView(
    string Kin, IReadOnlyList<Guid> AncestorIds, IReadOnlyList<KinshipStepView> ToPerson, IReadOnlyList<KinshipStepView> ToOther, KinshipCoupleView? Couple,
    IReadOnlyDictionary<Guid, string> KinOf, KinshipSharedView? Shared, IReadOnlyList<Guid> PossibleMatchIds,
    IReadOnlyList<Guid> AlternativeMatchIds);

// What the ancestors two people share are to each of them, one word for them all: "grandparents".
public sealed record KinshipSharedView(string ToPerson, string ToOther);

public sealed record KinshipStepView(Guid PersonId, IReadOnlyList<KinshipLinkView> Links);

// ParentPersonId is the parent the connection shows. PossibleMatchIds are the matches by which the relationship, which names the other person of
// each, joins the two shown; empty when it names them itself.
public sealed record KinshipLinkView(
    Guid RelationshipId, Guid ParentPersonId, string RelationshipType, string? Status, bool Unsourced, IReadOnlyList<Guid> PossibleMatchIds);

// The couple at one end. Side is person or other, whichever of the two is in it, and PartnerPersonId is who the steps lead to there.
// Children are those two co-parents share, by birth date with the undated last; empty for spouses and partners. PossibleMatchIds are the matches by
// which the couple, recorded for the other person of each, joins the two shown; empty for co-parents, whose children's links say it.
public sealed record KinshipCoupleView(string Side, Guid PartnerPersonId, string Relation, bool Ended, bool Unsourced, IReadOnlyList<KinshipStepView> Children,
    IReadOnlyList<Guid> PossibleMatchIds);

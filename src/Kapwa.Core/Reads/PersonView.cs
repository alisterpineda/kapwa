namespace Kapwa.Core.Reads;

// Masked says that the reader is given only the name, sex and family ties of the person, as one shown as living.
public sealed record PersonView(Guid Id, string Sex, int Version, IReadOnlyList<NameView> Names, IReadOnlyList<FactView> Facts, IReadOnlyList<RelationshipView> Relationships, IReadOnlyList<ExternalIdView> ExternalIds, IReadOnlyList<NamedInCitationView> NamedIn, IReadOnlyList<SiblingView> Siblings, IReadOnlyList<FamilyEventView> FamilyEvents, IReadOnlyList<CoupleView> Couples, IReadOnlyList<AssociationView> Associations, IReadOnlyList<PossibleMatchView> PossibleMatches, PersonPhotoView? Photo, UntrustedPersonText Untrusted, LifeStatusView? LifeStatus = null, bool Masked = false);

public sealed record UntrustedPersonText(string? Notes);

// One couple the person forms with another person, as Couples.Of works it out: spouse or partner, how it began and ended, and its facts.
public sealed record CoupleView(RelatedPersonView Person, string Relation, IReadOnlyList<CoupleMarkView> Marks, IReadOnlyList<Guid> FactIds);

// One fact of a couple: its type and date, and under untrusted its kind, the fact's value.
public sealed record CoupleMarkView(Guid FactId, string Type, DateView? Date, UntrustedMarkText Untrusted);

public sealed record UntrustedMarkText(string? Kind);

// One tie from the person to other people, as the person's page lists it. Kind citation_role is drawn from the roles on a citation's
// names: side held is a line for the person a role name is linked to (Role is theirs, About the people the citation's event is about,
// CitationNameId that name), and side about is a line for each person the event is about (Names the citation's names with that Role).
// EventType is the citation's record event, null when it has none or the audience may not see it.
// Kind association is an association record: side held when the person is its from person, about when its to person, with
// AssociationId, OtherPerson the person at the other end, Citations the citations it cites and Untrusted.Notes its notes.
public sealed record AssociationView(string Kind, string Role, string Side, Guid? CitationId, Guid? CitationNameId, Guid? AssociationId, string? EventType, IReadOnlyList<RelatedPersonView> About, IReadOnlyList<AssociationNameView> Names, RelatedPersonView? OtherPerson, IReadOnlyList<CitationLinkView> Citations, DateView? Date, UntrustedAssociationText Untrusted);

// A citation name in an about line: the person it is linked to, if any, and the name as written.
public sealed record AssociationNameView(Guid CitationNameId, RelatedPersonView? Person, UntrustedName Untrusted);

public sealed record UntrustedAssociationText(string? SourceTitle, string? Notes);

// Someone the person may be the same as. Status is disproven, or null while it is open, and Followed says whether the reads follow it.
public sealed record PossibleMatchView(Guid Id, RelatedPersonView OtherPerson, string? Status, bool Followed, UntrustedPossibleMatchText Untrusted);

public sealed record UntrustedPossibleMatchText(string? Notes);

public sealed record FamilyEventView(Guid FactId, string Type, string Relation, RelatedPersonView Person, DateView Date);

public sealed record SiblingView(RelatedPersonView Person, IReadOnlyList<SiblingTieView> Through);

public sealed record SiblingTieView(RelatedPersonView Parent, string RelationshipType, string? Status);

public sealed record ExternalIdView(Guid Id, string System, UntrustedExternalId Untrusted);

public sealed record UntrustedExternalId(string Value);

public sealed record NameView(Guid Id, int Order, string? Type, UntrustedName Untrusted, string SortKey, IReadOnlyList<NamePartView> Parts);

public sealed record NamePartView(string Type, UntrustedPartText Untrusted);

public sealed record UntrustedPartText(string Value);

public sealed record UntrustedName(string? NameAsWritten);

public sealed record FactView(Guid Id, string Type, string Kind, UntrustedFactText Untrusted, IReadOnlyList<FactParticipantView> Participants, DateView? Date, PlaceView? Place, int Order, bool Unsourced, IReadOnlyList<CitationLinkView> Citations);

public sealed record PlaceView(Guid Id, Guid? ParentPlaceId, UntrustedPlaceName Untrusted);

public sealed record UntrustedPlaceName(string Name);

public sealed record DateView(string Normalized, DateOnly SortDate, DateOnly? SortDateEnd, string Qualifier, string Calendar);

public sealed record UntrustedFactText(string? Value, string? Notes, string? MilitaryForce = null, string? Unit = null, string? Rank = null);

public sealed record FactParticipantView(Guid PersonId, string Role, string? Sex, UntrustedParticipantText Untrusted, LifeDatesView? Life = null);

public sealed record UntrustedParticipantText(string? RoleAsWritten, string? NameAsWritten);

public sealed record RelationshipView(Guid Id, string RelationshipType, string? Status, string Role, RelatedPersonView OtherPerson, IReadOnlyList<RelatedPersonView> CoParents, int Order, bool Unsourced, IReadOnlyList<CitationLinkView> Citations, UntrustedRelationshipText Untrusted);

public sealed record UntrustedRelationshipText(string? Notes);

public sealed record RelatedPersonView(Guid PersonId, string? Sex, UntrustedName Untrusted, LifeDatesView? Life = null);

public sealed record LifeDatesView(DateView? Birth, DateView? Death);

// PersonIds are the persons the citation's names are linked to; Untrusted.Names the first few names it writes.
public sealed record CitationLinkView(Guid CitationLinkId, Guid CitationId, Guid SourceId, UntrustedCitationLinkText Untrusted, DateView? RecordDate = null, CitationLocatorView? Locator = null, string? RecordEvent = null, IReadOnlyList<Guid>? PersonIds = null);

public sealed record UntrustedCitationLinkText(string SourceTitle, IReadOnlyList<string>? Names = null);

public sealed record NamedInCitationView(Guid CitationNameId, Guid CitationId, Guid SourceId, UntrustedCitationName Untrusted, DateView? RecordDate = null, CitationLocatorView? Locator = null, string? RecordEvent = null, string? Role = null);

public sealed record CitationLocatorView(UntrustedLocatorText Untrusted, IReadOnlyList<CitationHoldingView> Repositories);

public sealed record UntrustedLocatorText(string? Locator);

public sealed record UntrustedCitationName(string? NameAsWritten, string? Notes, string? SourceTitle);
namespace Kapwa.Core.Reads;

public sealed record PersonView(Guid Id, string Sex, string LivingStatus, int Version, IReadOnlyList<NameView> Names, IReadOnlyList<FactView> Facts, IReadOnlyList<RelationshipView> Relationships, IReadOnlyList<LinkedRecordPersonView> RecordPersons, IReadOnlyList<ExternalIdView> ExternalIds, IReadOnlyList<LinkedRecordPersonView> RejectedRecordPersons, IReadOnlyList<NamedInEntryView> Entries);

public sealed record ExternalIdView(string System, UntrustedExternalId Untrusted);

public sealed record UntrustedExternalId(string Value);

public sealed record NameView(Guid Id, int Order, UntrustedName Untrusted, string SortKey, IReadOnlyList<NamePartView> Parts);

public sealed record NamePartView(string Type, UntrustedPartText Untrusted);

public sealed record UntrustedPartText(string Value);

public sealed record UntrustedName(string? NameAsWritten);

public sealed record FactView(Guid Id, string Type, string Kind, UntrustedFactText Untrusted, IReadOnlyList<FactParticipantView> Participants, IReadOnlyList<SupportView> Support, DateView? Date, PlaceView? Place, int Order, bool Unsourced, IReadOnlyList<CitationLinkView> Citations);

public sealed record PlaceView(Guid Id, Guid? ParentPlaceId, UntrustedPlaceName Untrusted);

public sealed record UntrustedPlaceName(string Name);

public sealed record DateView(string Normalized, DateOnly SortDate, DateOnly? SortDateEnd, string Qualifier, string Calendar);

public sealed record UntrustedFactText(string? Value, string? DateAsWritten, string? PlaceAsWritten);

public sealed record FactParticipantView(Guid PersonId, string Role, bool Principal, UntrustedParticipantText Untrusted);

public sealed record UntrustedParticipantText(string? RoleAsWritten, string? NameAsWritten);

public sealed record RelationshipView(Guid Id, string Kind, string RelationshipType, string? Status, string Role, RelatedPersonView OtherPerson, IReadOnlyList<SupportView> Support, int Order, bool Unsourced, IReadOnlyList<CitationLinkView> Citations);

public sealed record RelatedPersonView(Guid PersonId, UntrustedName Untrusted);

public sealed record SupportView(Guid SupportLinkId, Guid ClaimId, string ClaimType, string Stance, string? Note, Guid CitationId, Guid SourceId, UntrustedClaimText Untrusted, DateView? Date = null, bool NeedsReview = false);

public sealed record UntrustedClaimText(string? Value, string? DateAsWritten, string? PlaceAsWritten, string? Informant, string? SourceTitle);

public sealed record LinkedRecordPersonView(Guid RecordPersonId, Guid CitationId, Guid IdentityLinkId, string Confidence, string? Reasoning, UntrustedRecordName Untrusted, Guid SourceId);

public sealed record UntrustedRecordName(string? NameAsWritten, string? SourceTitle);

public sealed record CitationLinkView(Guid CitationLinkId, Guid CitationId, Guid SourceId, UntrustedCitationLinkText Untrusted);

public sealed record UntrustedCitationLinkText(string? Quote, string? Note, string? SourceTitle);

public sealed record NamedInEntryView(Guid EntryNameId, Guid CitationId, Guid SourceId, UntrustedEntryName Untrusted);

public sealed record UntrustedEntryName(string? NameAsWritten, string? Description, string? SourceTitle);
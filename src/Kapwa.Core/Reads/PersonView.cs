namespace Kapwa.Core.Reads;

public sealed record PersonView(Guid Id, string Sex, string LivingStatus, int Version, IReadOnlyList<NameView> Names, IReadOnlyList<FactView> Facts, IReadOnlyList<RelationshipView> Relationships, IReadOnlyList<LinkedRecordPersonView> RecordPersons);

public sealed record NameView(Guid Id, int Order, UntrustedName Untrusted);

public sealed record UntrustedName(string? NameAsWritten);

public sealed record FactView(Guid Id, string Type, UntrustedFactText Untrusted, IReadOnlyList<FactParticipantView> Participants, IReadOnlyList<SupportView> Support);

public sealed record UntrustedFactText(string? Value, string? DateAsWritten, string? PlaceAsWritten);

public sealed record FactParticipantView(Guid PersonId, string Role, bool Principal, UntrustedParticipantText Untrusted);

public sealed record UntrustedParticipantText(string? RoleAsWritten, string? NameAsWritten);

public sealed record RelationshipView(Guid Id, string Kind, string RelationshipType, string? Status, string Role, RelatedPersonView OtherPerson, IReadOnlyList<SupportView> Support);

public sealed record RelatedPersonView(Guid PersonId, UntrustedName Untrusted);

public sealed record SupportView(Guid SupportLinkId, Guid ClaimId, string ClaimType, string Stance, string? Note, Guid CitationId, Guid SourceId, UntrustedClaimText Untrusted);

public sealed record UntrustedClaimText(string? Value, string? DateAsWritten, string? PlaceAsWritten, string? Informant, string? SourceTitle);

public sealed record LinkedRecordPersonView(Guid RecordPersonId, Guid CitationId, Guid IdentityLinkId, string Confidence, string? Reasoning, UntrustedName Untrusted);
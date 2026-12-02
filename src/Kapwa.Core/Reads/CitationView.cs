namespace Kapwa.Core.Reads;

public sealed record CitationView(Guid Id, int Version, SourceSummaryView Source, string? FolioSide, DateOnly? AccessDate, string? TemplateKey, int? TemplateVersion, UntrustedCitationText Untrusted, IReadOnlyList<CitationRecordPersonView> RecordPersons, IReadOnlyList<CitationClaimView> Claims, IReadOnlyList<MediaView> Media, IReadOnlyList<ExternalIdView> ExternalIds, IReadOnlyList<EntryNameView> Names, IReadOnlyList<CitedConclusionView> Cites);

public sealed record SourceSummaryView(Guid Id, string? TemplateKey, Guid? DerivedFromSourceId, UntrustedSourceText Untrusted);

public sealed record UntrustedSourceText(string Title, string? RepositoryName, string? Fields, string? Notes = null);

public sealed record UntrustedCitationText(string? Book, string? Folio, string? EntryNumber, string? Film, string? ImageNumber, string? Url, string? Fields, string? Notes = null);

public sealed record CitationRecordPersonView(Guid Id, int Position, UntrustedName Untrusted, IReadOnlyList<RecordPersonLinkView> Links);

public sealed record RecordPersonLinkView(Guid IdentityLinkId, Guid PersonId, string Status, string Confidence, string? Reasoning, UntrustedName Untrusted);

public sealed record CitationClaimView(Guid Id, int Position, string Type, string Quality, UntrustedClaimText Untrusted, IReadOnlyList<CitationClaimParticipantView> Participants, IReadOnlyList<ClaimSupportView> Supports, DateView? Date = null);

public sealed record CitationClaimParticipantView(Guid RecordPersonId, string Role, bool Principal, UntrustedParticipantText Untrusted);

public sealed record ClaimSupportView(Guid SupportLinkId, string TargetType, Guid TargetId, string Stance, string? Note, bool TargetDeleted, bool NeedsReview, string? ConclusionType, IReadOnlyList<RelatedPersonView> Persons);

public sealed record EntryNameView(Guid Id, int Position, UntrustedEntryNameText Untrusted, RelatedPersonView? Person);

public sealed record UntrustedEntryNameText(string? NameAsWritten, string? Description);

public sealed record CitedConclusionView(Guid CitationLinkId, int Position, string TargetType, Guid TargetId, string? ConclusionType, bool TargetDeleted, IReadOnlyList<RelatedPersonView> Persons, UntrustedCitationLinkText Untrusted);
namespace Kapwa.Core.Reads;

public sealed record CitationView(Guid Id, int Version, SourceSummaryView Source, DateView? Date, DateView? RecordDate, UntrustedCitationText Untrusted, IReadOnlyList<CitationHoldingView> Repositories, IReadOnlyList<MediaView> Media, IReadOnlyList<CitationNameView> Names, IReadOnlyList<CitedView> Cites, IReadOnlyList<CitationTranslationView> Translations, bool IsPrivate);

public sealed record SourceSummaryView(Guid Id, DateView? Date, UntrustedSourceText Untrusted, IReadOnlyList<HoldingView> Holdings, bool IsPrivate);

public sealed record UntrustedSourceText(string Title, string? Notes = null);

public sealed record UntrustedCitationText(string? Locator = null, string? Notes = null, string? Transcription = null);

public sealed record CitationTranslationView(Guid Id, string Language, string LanguageName, bool TranscriptionChanged, UntrustedCitationTranslationText Untrusted);

public sealed record UntrustedCitationTranslationText(string Text);

public sealed record CitationNameView(Guid Id, int Position, UntrustedCitationNameText Untrusted, RelatedPersonView? Person, string? Role = null);

public sealed record UntrustedCitationNameText(string? NameAsWritten, string? Notes);

public sealed record CitedView(Guid CitationLinkId, int Position, string TargetType, Guid TargetId, string? FactOrRelationshipType, bool TargetDeleted, IReadOnlyList<RelatedPersonView> Persons, CitedFactView? Fact = null, CitedRelationshipView? Relationship = null, int CitedByCount = 0, CitedAssociationView? Association = null);

public sealed record CitedFactView(UntrustedFactText Untrusted, IReadOnlyList<FactParticipantView> Participants, DateView? Date, PlaceView? Place);

public sealed record CitedRelationshipView(string RelationshipType, string? Status, UntrustedRelationshipText Untrusted);

public sealed record CitedAssociationView(string Role, UntrustedAssociationNotes Untrusted);

public sealed record UntrustedAssociationNotes(string? Notes);
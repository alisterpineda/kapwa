namespace Kapwa.Core.Reads;

public sealed record CitationView(Guid Id, int Version, SourceSummaryView Source, string? FolioSide, DateOnly? AccessDate, DateView? Date, DateView? RecordDate, UntrustedCitationText Untrusted, IReadOnlyList<CitationHoldingView> Repositories, IReadOnlyList<MediaView> Media, IReadOnlyList<ExternalIdView> ExternalIds, IReadOnlyList<CitationNameView> Names, IReadOnlyList<CitedConclusionView> Cites);

public sealed record SourceSummaryView(Guid Id, DateView? Date, UntrustedSourceText Untrusted, IReadOnlyList<HoldingView> Holdings);

public sealed record UntrustedSourceText(string Title, string? Notes = null, string? DateAsWritten = null);

public sealed record UntrustedCitationText(string? Book, string? Folio, string? EntryNumber, string? Film, string? ImageNumber, string? Url, string? Notes = null, string? DateAsWritten = null, string? Locator = null);

public sealed record CitationNameView(Guid Id, int Position, UntrustedCitationNameText Untrusted, RelatedPersonView? Person);

public sealed record UntrustedCitationNameText(string? NameAsWritten, string? Description);

public sealed record CitedConclusionView(Guid CitationLinkId, int Position, string TargetType, Guid TargetId, string? ConclusionType, bool TargetDeleted, IReadOnlyList<RelatedPersonView> Persons, CitedFactView? Fact = null, CitedRelationshipView? Relationship = null, int CitedByCount = 0);

public sealed record CitedFactView(UntrustedFactText Untrusted, IReadOnlyList<FactParticipantView> Participants, DateView? Date, PlaceView? Place);

public sealed record CitedRelationshipView(string RelationshipType, string? Status, UntrustedRelationshipText Untrusted);
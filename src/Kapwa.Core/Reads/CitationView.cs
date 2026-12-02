namespace Kapwa.Core.Reads;

public sealed record CitationView(Guid Id, int Version, SourceSummaryView Source, string? FolioSide, DateOnly? AccessDate, UntrustedCitationText Untrusted, IReadOnlyList<MediaView> Media, IReadOnlyList<ExternalIdView> ExternalIds, IReadOnlyList<EntryNameView> Names, IReadOnlyList<CitedConclusionView> Cites);

public sealed record SourceSummaryView(Guid Id, Guid? DerivedFromSourceId, UntrustedSourceText Untrusted);

public sealed record UntrustedSourceText(string Title, string? RepositoryName, string? Notes = null);

public sealed record UntrustedCitationText(string? Book, string? Folio, string? EntryNumber, string? Film, string? ImageNumber, string? Url, string? Notes = null);

public sealed record EntryNameView(Guid Id, int Position, UntrustedEntryNameText Untrusted, RelatedPersonView? Person);

public sealed record UntrustedEntryNameText(string? NameAsWritten, string? Description);

public sealed record CitedConclusionView(Guid CitationLinkId, int Position, string TargetType, Guid TargetId, string? ConclusionType, bool TargetDeleted, IReadOnlyList<RelatedPersonView> Persons, UntrustedCitationLinkText Untrusted);
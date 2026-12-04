namespace Kapwa.Core.Reads;

public sealed record SourceBundleResult(
    Guid? BatchId,
    Guid SourceId,
    Guid CitationId,
    bool Created,
    IReadOnlyList<CitationNameId> Names,
    IReadOnlyList<CitationFactId> Facts,
    IReadOnlyList<CitationRelationshipId> Relationships,
    IReadOnlyList<SkippedRow> Skipped);

// A row a load left alone because it was edited or removed in the browser: its record type, its ID and edited_by_hand or deleted_by_hand.
public sealed record SkippedRow(string RecordType, Guid Id, string Reason);

public sealed record CitationNameId(string Ref, Guid Id, Guid? PersonId = null);

public sealed record CitationFactId(Guid FactId, Guid CitationLinkId, bool Created);

public sealed record CitationRelationshipId(Guid RelationshipId, Guid CitationLinkId, bool Created);
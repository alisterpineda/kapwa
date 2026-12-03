namespace Kapwa.Core.Reads;

public sealed record SourceBundleResult(
    Guid? BatchId,
    Guid SourceId,
    Guid CitationId,
    bool Created,
    IReadOnlyList<EntryNameId> Names,
    IReadOnlyList<EntryFactId> Facts,
    IReadOnlyList<EntryRelationshipId> Relationships,
    IReadOnlyList<SkippedRow> Skipped);

// A row a load left alone because it was edited or removed in the browser: its record type, its ID and edited_by_hand or deleted_by_hand.
public sealed record SkippedRow(string RecordType, Guid Id, string Reason);

public sealed record EntryNameId(string Ref, Guid Id, Guid? PersonId = null);

public sealed record EntryFactId(Guid FactId, Guid CitationLinkId, bool Created);

public sealed record EntryRelationshipId(Guid RelationshipId, Guid CitationLinkId, bool Created);
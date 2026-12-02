namespace Kapwa.Core.Reads;

public sealed record SourceBundleResult(
    Guid? BatchId,
    Guid SourceId,
    Guid CitationId,
    bool Created,
    IReadOnlyList<RecordPersonId> RecordPersons,
    IReadOnlyList<Guid> ClaimIds,
    IReadOnlyList<EntryNameId> Names,
    IReadOnlyList<EntryFactId> Facts,
    IReadOnlyList<EntryRelationshipId> Relationships);

public sealed record RecordPersonId(string Ref, Guid Id, Guid? PersonId = null);

public sealed record EntryNameId(string Ref, Guid Id, Guid? PersonId = null);

public sealed record EntryFactId(Guid FactId, Guid CitationLinkId, bool Created);

public sealed record EntryRelationshipId(Guid RelationshipId, Guid CitationLinkId, bool Created);
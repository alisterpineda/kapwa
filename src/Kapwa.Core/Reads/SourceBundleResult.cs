namespace Kapwa.Core.Reads;

public sealed record SourceBundleResult(
    Guid? BatchId,
    Guid SourceId,
    Guid CitationId,
    IReadOnlyList<CitationNameId> Names,
    IReadOnlyList<CitationFactId> Facts,
    IReadOnlyList<CitationRelationshipId> Relationships);

public sealed record CitationNameId(string Ref, Guid Id, Guid? PersonId = null);

public sealed record CitationFactId(Guid FactId, Guid CitationLinkId, bool Created);

public sealed record CitationRelationshipId(Guid RelationshipId, Guid CitationLinkId, bool Created);
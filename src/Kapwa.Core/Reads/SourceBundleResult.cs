namespace Kapwa.Core.Reads;

public sealed record SourceBundleResult(
    Guid? BatchId,
    Guid SourceId,
    Guid CitationId,
    IReadOnlyList<CitationNameId> Names,
    IReadOnlyList<CitationFactId> Facts,
    IReadOnlyList<CitationRelationshipId> Relationships);

public sealed record CitationNameId(string Ref, Guid Id, Guid? PersonId = null);

// Filled names the values the call filled on an existing fact: value, date, placeId or notes. NewPlaceId is the last place of the item's
// new place, the one the fact was put at.
public sealed record CitationFactId(Guid FactId, Guid CitationLinkId, bool Created, IReadOnlyList<string> Filled, Guid? NewPlaceId = null);

public sealed record CitationRelationshipId(Guid RelationshipId, Guid CitationLinkId, bool Created);
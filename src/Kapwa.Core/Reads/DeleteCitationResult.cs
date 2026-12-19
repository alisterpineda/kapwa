namespace Kapwa.Core.Reads;

// What deleting a citation answers: the batch, and the facts, relationships and associations it left with no citation.
public sealed record DeleteCitationResult(
    Guid? BatchId,
    IReadOnlyList<Guid> UnsourcedFactIds,
    IReadOnlyList<Guid> UnsourcedRelationshipIds,
    IReadOnlyList<Guid> UnsourcedAssociationIds);

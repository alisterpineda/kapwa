namespace Kapwa.Core.Conclusions;

// The values an edit gives; a value left null keeps what is stored, and a name listed in Clear empties its value.
public sealed record ConclusionPatch(
    string? Value = null,
    string? Date = null,
    Guid? PlaceId = null,
    string? Notes = null,
    string? RelationshipType = null,
    string? Status = null,
    IReadOnlyList<string>? Clear = null);

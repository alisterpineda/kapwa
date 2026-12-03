using Kapwa.Core.Conclusions;

namespace Kapwa.Core.Evidence;

// An entry as the browser saves it whole: its source and locators, its names, and the facts and relationships it states.
public sealed record EntrySave(
    Guid? SourceId,
    NewSource? Source,
    NewCitation Citation,
    IReadOnlyList<EntrySaveName>? Names,
    IReadOnlyList<EntrySaveFact>? Facts,
    IReadOnlyList<EntrySaveRelationship>? Relationships,
    EntrySaveRemovals? Remove);

public sealed record EntrySaveName(string Ref, Guid? Id, string? NameAsWritten, string? Description, Guid? PersonId, NewPerson? Person);

public sealed record EntrySaveParticipant(string Name, string Role);

public sealed record EntrySaveFact(
    Guid? CitationLinkId,
    string? Type,
    IReadOnlyList<EntrySaveParticipant>? Participants,
    Guid? FactId,
    string? Value,
    string? DateAsWritten,
    string? Date,
    string? PlaceAsWritten,
    Guid? PlaceId,
    string? Quote);

public sealed record EntrySaveRelationship(Guid? CitationLinkId, string? Kind, string? From, string? To, string? RelationshipType, string? Quote);

public sealed record EntrySaveRemovals(IReadOnlyList<Guid>? NameIds, IReadOnlyList<Guid>? CitationLinkIds, IReadOnlyList<Guid>? CitationLinkIdsWithConclusion);

public sealed record SavedEntry(Guid CitationId, Guid SourceId);

using Kapwa.Core.Conclusions;

namespace Kapwa.Core.Evidence;

// A citation as the browser saves it whole: its source and locators, its names, and the facts and relationships it states.
public sealed record CitationSave(
    Guid? SourceId,
    NewSource? Source,
    NewCitation Citation,
    IReadOnlyList<CitationSaveName>? Names,
    IReadOnlyList<CitationSaveFact>? Facts,
    IReadOnlyList<CitationSaveRelationship>? Relationships,
    CitationSaveRemovals? Remove);

public sealed record CitationSaveName(string Ref, Guid? Id, string? NameAsWritten, string? Description, Guid? PersonId, NewPerson? Person);

public sealed record CitationSaveParticipant(string Name, string Role);

public sealed record CitationSaveFact(
    Guid? CitationLinkId,
    string? Type,
    IReadOnlyList<CitationSaveParticipant>? Participants,
    Guid? FactId,
    string? Value,
    string? DateAsWritten,
    string? Date,
    string? PlaceAsWritten,
    Guid? PlaceId,
    string? Quote);

public sealed record CitationSaveRelationship(Guid? CitationLinkId, string? Kind, string? From, string? To, string? RelationshipType, string? Quote);

public sealed record CitationSaveRemovals(IReadOnlyList<Guid>? NameIds, IReadOnlyList<Guid>? CitationLinkIds, IReadOnlyList<Guid>? CitationLinkIdsWithConclusion);

public sealed record SavedCitation(Guid CitationId, Guid SourceId);

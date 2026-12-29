using Kapwa.Core.Services;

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

public sealed record CitationSaveName(string Ref, Guid? Id, string? NameAsWritten, string? Notes, Guid? PersonId, NewPerson? Person, string? Role = null);

public sealed record CitationSaveParticipant(string Name, string Role);

// Notes are written only on a fact the save creates; a fact it cites by FactId keeps its own.
public sealed record CitationSaveFact(
    Guid? CitationLinkId,
    string? Type,
    IReadOnlyList<CitationSaveParticipant>? Participants,
    Guid? FactId,
    string? Value,
    string? Date,
    Guid? PlaceId,
    string? Notes = null,
    string? MilitaryForce = null,
    string? Unit = null,
    string? Rank = null);

// A line gives either the two people or the RelationshipId of a relationship to cite. Status and Notes are written only on a
// relationship the save creates; a live relationship it cites keeps its own.
public sealed record CitationSaveRelationship(string? Kind, string? From, string? To, string? RelationshipType, string? Status = null, string? Notes = null, Guid? RelationshipId = null);

public sealed record CitationSaveRemovals(IReadOnlyList<Guid>? NameIds, IReadOnlyList<Guid>? CitationLinkIds, IReadOnlyList<Guid>? CitationLinkIdsWithFactOrRelationship, IReadOnlyList<Guid>? CitationHoldingIds = null, IReadOnlyList<string>? TranslationLanguages = null);

public sealed record SavedCitation(Guid CitationId, Guid SourceId);
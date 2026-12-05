using System.Text.Json;

using Kapwa.Core.Conclusions;
using Kapwa.Core.ExternalIds;

namespace Kapwa.Core.Evidence;

public sealed record SourceBundle(
    Guid? SourceId,
    NewSource? Source,
    NewCitation Citation,
    IReadOnlyList<NewCitationName> Names,
    IReadOnlyList<NewCitationFact>? Facts = null,
    IReadOnlyList<NewCitationRelationship>? Relationships = null);

public sealed record NewSource(string Title, string? Notes = null, IReadOnlyList<NewHolding>? Holdings = null, string? DateAsWritten = null, string? Date = null);

// A repository that holds a source, given by name, with a note on what it holds there.
public sealed record NewHolding(string RepositoryName, string? Note = null, string? Url = null);

public sealed record NewCitation(string? Book = null, string? Folio = null, string? FolioSide = null, string? EntryNumber = null, string? Film = null, string? ImageNumber = null, string? Url = null, DateOnly? AccessDate = null, NewExternalId? ExternalId = null, string? Notes = null, string? DateAsWritten = null, string? Date = null);

public sealed record NewCitationName(string Ref, string? NameAsWritten = null, string? Description = null, Guid? PersonId = null, NewCitationPerson? Person = null);

public sealed record NewCitationPerson(string NameAsWritten, string? Sex = null, string? LivingStatus = null, IReadOnlyList<NewNamePart>? NameParts = null, NewExternalId? ExternalId = null);

public sealed record NewCitationFact(
    string? Type = null,
    IReadOnlyList<NewCitationFactParticipant>? Participants = null,
    string? Value = null,
    string? DateAsWritten = null,
    string? Date = null,
    string? PlaceAsWritten = null,
    Guid? PlaceId = null,
    int? Order = null,
    string? Ref = null,
    Guid? FactId = null,
    string? SameAs = null,
    string? Quote = null,
    string? Note = null,
    string? FactNotes = null);

public sealed record NewCitationFactParticipant(string Name, string Role, string? RoleAsWritten = null);

public sealed record NewCitationRelationship(string From, string To, string? RelationshipType = null, string? Status = null, int? Order = null, string? Quote = null, string? Note = null, string? RelationshipNotes = null, string? Kind = null);

// A fact a citation states, written new or already in the tree, with the words that cite it; exactly one of Fact and FactId.
public sealed record NewCitedFact(NewFact? Fact = null, Guid? FactId = null, string? Quote = null, string? Note = null);

public sealed record NewCitedRelationship(Guid FromPersonId, Guid ToPersonId, string? RelationshipType = null, string? Status = null, string? Quote = null, string? Note = null, string? Kind = null);

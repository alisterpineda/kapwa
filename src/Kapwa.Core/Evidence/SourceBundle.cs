using System.Text.Json;

using Kapwa.Core.Conclusions;
using Kapwa.Core.ExternalIds;

namespace Kapwa.Core.Evidence;

public sealed record SourceBundle(
    Guid? SourceId,
    NewSource? Source,
    NewCitation Citation,
    IReadOnlyList<NewEntryName> Names,
    IReadOnlyList<NewEntryFact>? Facts = null,
    IReadOnlyList<NewEntryRelationship>? Relationships = null);

public sealed record NewSource(string Title, string? RepositoryName = null, Guid? DerivedFromSourceId = null, string? Notes = null);

public sealed record NewCitation(string? Book = null, string? Folio = null, string? FolioSide = null, string? EntryNumber = null, string? Film = null, string? ImageNumber = null, string? Url = null, DateOnly? AccessDate = null, NewExternalId? ExternalId = null, string? Notes = null);

public sealed record NewHandCitation(Guid? SourceId, NewSource? Source, NewCitation Citation);

public sealed record NewEntryName(string Ref, string? NameAsWritten = null, string? Description = null, Guid? PersonId = null, NewEntryPerson? Person = null);

public sealed record NewEntryPerson(string NameAsWritten, string? Sex = null, string? LivingStatus = null, IReadOnlyList<NewNamePart>? NameParts = null, NewExternalId? ExternalId = null);

public sealed record NewEntryFact(
    string? Type = null,
    IReadOnlyList<NewEntryFactParticipant>? Participants = null,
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
    string? Note = null);

public sealed record NewEntryFactParticipant(string Name, string Role, string? RoleAsWritten = null);

public sealed record NewEntryRelationship(string Kind, string From, string To, string? RelationshipType = null, string? Status = null, int? Order = null, string? Quote = null, string? Note = null);

// A fact an entry states, written new or already in the tree, with the words that cite it; exactly one of Fact and FactId.
public sealed record NewCitedFact(NewFact? Fact = null, Guid? FactId = null, string? Quote = null, string? Note = null);

public sealed record NewCitedRelationship(string Kind, Guid FromPersonId, Guid ToPersonId, string? RelationshipType = null, string? Status = null, string? Quote = null, string? Note = null);

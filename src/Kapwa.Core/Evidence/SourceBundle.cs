using System.Text.Json;

using Kapwa.Core.ExternalIds;
using Kapwa.Core.Services;

namespace Kapwa.Core.Evidence;

// OtherCitationIdsAtLink lists the citations with a copy at one of the bundle's links that the caller found to be of other records.
public sealed record SourceBundle(
    Guid? SourceId,
    NewSource? Source,
    NewCitation Citation,
    IReadOnlyList<NewCitationName> Names,
    IReadOnlyList<NewCitationFact>? Facts = null,
    IReadOnlyList<NewCitationRelationship>? Relationships = null,
    IReadOnlyList<Guid>? OtherCitationIdsAtLink = null);

// IsPrivate left out makes a new source public, and leaves a stored one as it is.
public sealed record NewSource(string Title, string? Notes = null, IReadOnlyList<NewHolding>? Holdings = null, string? Date = null, bool? IsPrivate = null);

// The changes one call makes to a source: its own values, and its holdings added, changed and removed. Clear takes notes and date.
public sealed record SourcePatch(
    string? Title = null,
    string? Notes = null,
    string? Date = null,
    IReadOnlyList<string>? Clear = null,
    IReadOnlyList<NewHolding>? AddHoldings = null,
    IReadOnlyList<HoldingChange>? ChangeHoldings = null,
    IReadOnlyList<Guid>? RemoveHoldingIds = null,
    bool? IsPrivate = null);

// A stored holding, by its ID, with the values to change; Clear takes note and url.
public sealed record HoldingChange(Guid Id, string? Note = null, string? Url = null, IReadOnlyList<string>? Clear = null);

// A repository that holds a source, given by name, with a note on what it holds there.
public sealed record NewHolding(string RepositoryName, string? Note = null, string? Url = null);

// A stored holding's note and link, as the browser changes them.
public sealed record HoldingDetails(string? Note = null, string? Url = null);

// A translation of a citation's transcription, in a registered language subtag.
public sealed record NewCitationTranslation(string Language, string Text);

// IsPrivate left out makes a new citation public, and leaves a stored one as it is.
public sealed record NewCitation(string? Locator = null, string? Notes = null, string? Date = null, IReadOnlyList<NewCitationRepository>? Repositories = null, string? Transcription = null, IReadOnlyList<NewCitationTranslation>? Translations = null, bool? IsPrivate = null);

// A copy of a citation's source at one repository, given by the repository's name or ID. Id names a stored copy and is only for the browser's save.
public sealed record NewCitationRepository(string? RepositoryName = null, Guid? RepositoryId = null, string? Locator = null, string? Url = null, Guid? Id = null);

// ExternalId goes with PersonId and is given to that person; a new person carries theirs in Person.
public sealed record NewCitationName(string Ref, string? NameAsWritten = null, string? Notes = null, Guid? PersonId = null, NewCitationPerson? Person = null, string? Role = null, NewExternalId? ExternalId = null);

public sealed record NewCitationPerson(string NameAsWritten, string? Sex = null, IReadOnlyList<NewNamePart>? NameParts = null, NewExternalId? ExternalId = null);

public sealed record NewCitationFact(
    string? Type = null,
    IReadOnlyList<NewCitationFactParticipant>? Participants = null,
    string? Value = null,
    string? Date = null,
    Guid? PlaceId = null,
    int? Order = null,
    Guid? FactId = null,
    string? FactNotes = null,
    NewPlacePath? NewPlace = null);

// Places to create, parent first, each inside the one before it and the first inside ParentPlaceId, or at the top.
public sealed record NewPlacePath(IReadOnlyList<string> Names, Guid? ParentPlaceId = null);

public sealed record NewCitationFactParticipant(string Name, string Role, string? RoleAsWritten = null);

public sealed record NewCitationRelationship(string From, string To, string? RelationshipType = null, string? Status = null, int? Order = null, string? RelationshipNotes = null, string? Kind = null);

// A fact a citation states, written new or already in the tree; exactly one of Fact and FactId.
public sealed record NewCitedFact(NewFact? Fact = null, Guid? FactId = null);

public sealed record NewCitedRelationship(Guid FromPersonId, Guid ToPersonId, string? RelationshipType = null, string? Status = null, string? Kind = null);
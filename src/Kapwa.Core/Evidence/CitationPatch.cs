using Kapwa.Core.Services;

namespace Kapwa.Core.Evidence;

// The changes one call makes to a stored citation. Only what it names changes: a value left out keeps what is stored, a value named
// in Clear is emptied, and a copy or name it does not mention stays as it is. A source named, by SourceId or as a new one, moves the
// citation to it, its copies moving with it.
public sealed record CitationPatch(
    string? Locator = null,
    string? Notes = null,
    string? Date = null,
    IReadOnlyList<string>? Clear = null,
    IReadOnlyList<CitationCopyAdd>? AddCopies = null,
    IReadOnlyList<CitationCopyChange>? ChangeCopies = null,
    IReadOnlyList<Guid>? RemoveCopyIds = null,
    IReadOnlyList<CitationNameAdd>? AddNames = null,
    IReadOnlyList<CitationNameChange>? ChangeNames = null,
    IReadOnlyList<Guid>? RemoveNameIds = null,
    IReadOnlyList<CitationFactAdd>? AddFacts = null,
    IReadOnlyList<CitationRelationshipAdd>? AddRelationships = null,
    IReadOnlyList<Guid>? RemoveLinkIds = null,
    IReadOnlyList<Guid>? RemoveLinkIdsWithFactOrRelationship = null,
    string? Transcription = null,
    IReadOnlyList<NewCitationTranslation>? SetTranslations = null,
    IReadOnlyList<string>? RemoveTranslationLanguages = null,
    IReadOnlyList<CitationImageChange>? ChangeImages = null,
    IReadOnlyList<Guid>? RemoveImageIds = null,
    Guid? SourceId = null,
    NewSource? Source = null,
    bool? IsPrivate = null);

// A stored image of the citation, by its ID, with the values to change; Clear takes name and repositoryName.
public sealed record CitationImageChange(Guid Id, string? Name = null, string? RepositoryName = null, IReadOnlyList<string>? Clear = null);

// A copy of the citation's source at a repository the citation has no copy at yet, given by the repository's name.
public sealed record CitationCopyAdd(string RepositoryName, string? Locator = null, string? Url = null);

// A stored copy, by its ID, with the values to change; Clear takes locator and url.
public sealed record CitationCopyChange(Guid Id, string? Locator = null, string? Url = null, IReadOnlyList<string>? Clear = null);

// A name the record writes that the citation does not list yet, with the person it is, if any: an existing one or a new one.
public sealed record CitationNameAdd(string Ref, string NameAsWritten, string? Notes = null, Guid? PersonId = null, NewPerson? Person = null, string? Role = null);

// A stored name, by its ID, with the changes to make: new text or notes, a link to a person (an existing one or a new one), or an
// unlink. Clear takes notes and role.
public sealed record CitationNameChange(
    Guid Id,
    string? NameAsWritten = null,
    string? Notes = null,
    Guid? LinkPersonId = null,
    NewPerson? LinkPerson = null,
    bool Unlink = false,
    IReadOnlyList<string>? Clear = null,
    string? Role = null);

// A fact the citation is to cite: a new one with its type and participants, or one the tree holds, by FactId alone.
public sealed record CitationFactAdd(
    string? Type = null,
    IReadOnlyList<CitationPatchParticipant>? Participants = null,
    string? Value = null,
    string? Date = null,
    Guid? PlaceId = null,
    string? Notes = null,
    Guid? FactId = null,
    string? MilitaryForce = null,
    string? Unit = null,
    string? Rank = null);

// A person in a fact, given by a name: Name, the ref of a name the same call adds, or CitationNameId, a stored name of the citation.
public sealed record CitationPatchParticipant(string Role, string? Name = null, Guid? CitationNameId = null);

// A parent-child relationship the citation is to cite, from the parent to the child, each given by a name as a participant is.
// A live relationship between the same parent and child is cited instead of creating another.
public sealed record CitationRelationshipAdd(
    string? From = null,
    Guid? FromCitationNameId = null,
    string? To = null,
    Guid? ToCitationNameId = null,
    string? RelationshipType = null,
    string? Status = null,
    string? Notes = null);

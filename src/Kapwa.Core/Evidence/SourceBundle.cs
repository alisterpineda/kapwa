using System.Text.Json;

using Kapwa.Core.Conclusions;
using Kapwa.Core.ExternalIds;

namespace Kapwa.Core.Evidence;

public sealed record SourceBundle(
    Guid? SourceId,
    NewSource? Source,
    NewCitation Citation,
    IReadOnlyList<NewRecordPerson>? RecordPersons = null,
    IReadOnlyList<NewClaim>? Claims = null,
    IReadOnlyList<NewEntryName>? Names = null,
    IReadOnlyList<NewEntryFact>? Facts = null,
    IReadOnlyList<NewEntryRelationship>? Relationships = null);

public sealed record NewSource(string Title, string? TemplateKey = null, JsonElement? Fields = null, string? RepositoryName = null, Guid? DerivedFromSourceId = null, string? Notes = null);

public sealed record NewCitation(string? Book = null, string? Folio = null, string? FolioSide = null, string? EntryNumber = null, string? Film = null, string? ImageNumber = null, string? Url = null, DateOnly? AccessDate = null, string? TemplateKey = null, JsonElement? Fields = null, NewExternalId? ExternalId = null, string? Notes = null);

public sealed record NewRecordPerson(string Ref, string? NameAsWritten = null);

public sealed record NewClaim(string Type, IReadOnlyList<NewClaimParticipant> Participants, string? Value = null, string? DateAsWritten = null, string? PlaceAsWritten = null, string? Informant = null, string? Quality = null, string? Date = null);

public sealed record NewClaimParticipant(string RecordPerson, string Role, string? RoleAsWritten = null, bool Principal = false);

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
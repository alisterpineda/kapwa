namespace Kapwa.Core.Conclusions;

public sealed record NewConclusion(string Kind, NewPerson? Person = null, NewFact? Fact = null, NewRelationship? Relationship = null, NewPlace? Place = null);

public sealed record NewPerson(string NameAsWritten, string? Sex = null, IReadOnlyList<NewNamePart>? NameParts = null, string? Notes = null);

public sealed record NewNamePart(string Type, string Value);

public sealed record NewPersonName(string NameAsWritten, IReadOnlyList<NewNamePart>? NameParts = null);

public sealed record NewFact(string Type, IReadOnlyList<NewFactParticipant> Participants, string? Value = null, string? Date = null, Guid? PlaceId = null, int? Order = null, string? Notes = null);

public sealed record NewFactParticipant(Guid PersonId, string Role, string? RoleAsWritten = null);

public sealed record NewRelationship(Guid ParentPersonId, Guid ChildPersonId, string? RelationshipType = null, string? Status = null, int? Order = null, string? Notes = null);

public sealed record NewPlace(string Name, Guid? ParentPlaceId = null, IReadOnlyList<string>? AlternativeNames = null, string? Notes = null);

public sealed record NewRelative(string Relation, Guid? PersonId = null, NewPerson? Person = null, string? RelationshipType = null, string? Status = null, IReadOnlyList<ExistingCitation>? Citations = null, string? Notes = null);

public sealed record ExistingCitation(Guid CitationId);

public sealed record NewPersonFact(string Type, string? Value = null, string? Date = null, Guid? PlaceId = null, string? Notes = null, IReadOnlyList<ExistingCitation>? Citations = null);
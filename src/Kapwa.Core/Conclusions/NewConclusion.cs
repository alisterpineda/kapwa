namespace Kapwa.Core.Conclusions;

public sealed record NewConclusion(string Kind, NewPerson? Person = null, NewFact? Fact = null, NewRelationship? Relationship = null);

public sealed record NewPerson(string NameAsWritten, string? Sex = null, string? LivingStatus = null);

public sealed record NewFact(string Type, IReadOnlyList<NewFactParticipant> Participants, string? Value = null, string? DateAsWritten = null, string? PlaceAsWritten = null);

public sealed record NewFactParticipant(Guid PersonId, string Role, string? RoleAsWritten = null, bool Principal = false);

public sealed record NewRelationship(Guid ParentPersonId, Guid ChildPersonId, string? RelationshipType = null, string? Status = null);
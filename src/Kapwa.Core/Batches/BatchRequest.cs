using System.Text.Json.Serialization;

namespace Kapwa.Core.Batches;

public sealed record BatchRequest(Guid? TreeId, IReadOnlyList<BatchOperation> Operations, string? IdempotencyKey = null, string? Fingerprint = null);

[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(CreateTreeOperation), "tree.create")]
[JsonDerivedType(typeof(RenameTreeOperation), "tree.rename")]
[JsonDerivedType(typeof(CreateRepositoryOperation), "repository.create")]
[JsonDerivedType(typeof(CreateSourceOperation), "source.create")]
[JsonDerivedType(typeof(CreateCitationOperation), "citation.create")]
[JsonDerivedType(typeof(UpdateSourceOperation), "source.update")]
[JsonDerivedType(typeof(UpdateCitationOperation), "citation.update")]
[JsonDerivedType(typeof(UpdateRecordPersonOperation), "record_person.update")]
[JsonDerivedType(typeof(UpdateClaimOperation), "claim.update")]
[JsonDerivedType(typeof(UpdateClaimParticipantOperation), "claim_participant.update")]
[JsonDerivedType(typeof(CreateRecordPersonOperation), "record_person.create")]
[JsonDerivedType(typeof(CreateClaimOperation), "claim.create")]
[JsonDerivedType(typeof(CreateClaimParticipantOperation), "claim_participant.create")]
[JsonDerivedType(typeof(CreatePersonOperation), "person.create")]
[JsonDerivedType(typeof(CreatePersonNameOperation), "person_name.create")]
[JsonDerivedType(typeof(CreateNamePartOperation), "name_part.create")]
[JsonDerivedType(typeof(CreatePlaceOperation), "place.create")]
[JsonDerivedType(typeof(CreateFactOperation), "fact.create")]
[JsonDerivedType(typeof(CreateFactParticipantOperation), "fact_participant.create")]
[JsonDerivedType(typeof(CreateRelationshipOperation), "relationship.create")]
[JsonDerivedType(typeof(CreateIdentityLinkOperation), "identity_link.create")]
[JsonDerivedType(typeof(CreateSupportLinkOperation), "support_link.create")]
[JsonDerivedType(typeof(CreateExternalIdOperation), "external_id.create")]
[JsonDerivedType(typeof(CreateMediaOperation), "media.create")]
public abstract record BatchOperation(string? Ref)
{
    // The records this operation points at. The executor validates every one before any write.
    internal virtual IReadOnlyList<RecordRef> References => [];
}

public sealed record CreateTreeOperation(string? Ref, string Name) : BatchOperation(Ref);

public sealed record RenameTreeOperation(string? Ref, RecordRef Tree, string Name) : BatchOperation(Ref)
{
    internal override IReadOnlyList<RecordRef> References => [Tree];
}

public sealed record CreateRepositoryOperation(string? Ref, string Name) : BatchOperation(Ref);

public sealed record CreateSourceOperation(string? Ref, string Title, string? TemplateKey, string? Fields, RecordRef? Repository = null, RecordRef? DerivedFrom = null) : BatchOperation(Ref)
{
    internal override IReadOnlyList<RecordRef> References => [.. Repository is { } repository ? [repository] : Array.Empty<RecordRef>(), .. DerivedFrom is { } derivedFrom ? [derivedFrom] : Array.Empty<RecordRef>()];
}

public sealed record CreateCitationOperation(string? Ref, RecordRef Source, string? Book, string? Folio, string? FolioSide, string? EntryNumber, string? Film, string? ImageNumber, string? Url, DateOnly? AccessDate, string? TemplateKey, string? Fields, bool HasExternalId = false) : BatchOperation(Ref)
{
    internal override IReadOnlyList<RecordRef> References => [Source];
}

public sealed record CreateRecordPersonOperation(string? Ref, RecordRef Citation, int Position, string? NameAsWritten) : BatchOperation(Ref)
{
    internal override IReadOnlyList<RecordRef> References => [Citation];
}

public sealed record CreateClaimOperation(string? Ref, RecordRef Citation, int Position, string Type, string? Value, string? DateAsWritten, string? PlaceAsWritten, string? Informant, string Quality, string? Date = null) : BatchOperation(Ref)
{
    internal override IReadOnlyList<RecordRef> References => [Citation];
}

public sealed record CreateClaimParticipantOperation(string? Ref, RecordRef Claim, RecordRef RecordPerson, string Role, string? RoleAsWritten, bool IsPrincipal, int Position = 0) : BatchOperation(Ref)
{
    internal override IReadOnlyList<RecordRef> References => [Claim, RecordPerson];
}

public sealed record UpdateSourceOperation(string? Ref, RecordRef Source, string Title, string? TemplateKey, string? Fields, RecordRef? Repository = null, RecordRef? DerivedFrom = null) : BatchOperation(Ref)
{
    internal override IReadOnlyList<RecordRef> References => [Source, .. Repository is { } repository ? [repository] : Array.Empty<RecordRef>(), .. DerivedFrom is { } derivedFrom ? [derivedFrom] : Array.Empty<RecordRef>()];
}

public sealed record UpdateCitationOperation(string? Ref, RecordRef Citation, string? Book, string? Folio, string? FolioSide, string? EntryNumber, string? Film, string? ImageNumber, string? Url, DateOnly? AccessDate, string? TemplateKey, string? Fields, bool HasExternalId = false) : BatchOperation(Ref)
{
    internal override IReadOnlyList<RecordRef> References => [Citation];
}

public sealed record UpdateRecordPersonOperation(string? Ref, RecordRef RecordPerson, string? NameAsWritten) : BatchOperation(Ref)
{
    internal override IReadOnlyList<RecordRef> References => [RecordPerson];
}

public sealed record UpdateClaimOperation(string? Ref, RecordRef Claim, string Type, string? Value, string? DateAsWritten, string? PlaceAsWritten, string? Informant, string Quality, string? Date = null) : BatchOperation(Ref)
{
    internal override IReadOnlyList<RecordRef> References => [Claim];
}

public sealed record UpdateClaimParticipantOperation(string? Ref, RecordRef Participant, RecordRef RecordPerson, string Role, string? RoleAsWritten, bool IsPrincipal) : BatchOperation(Ref)
{
    internal override IReadOnlyList<RecordRef> References => [Participant, RecordPerson];
}

public sealed record CreatePersonOperation(string? Ref, string Sex, string LivingStatus) : BatchOperation(Ref);

public sealed record CreatePersonNameOperation(string? Ref, RecordRef Person, string NameAsWritten, int Order, string? SortKey = null) : BatchOperation(Ref)
{
    internal override IReadOnlyList<RecordRef> References => [Person];
}

public sealed record CreateNamePartOperation(string? Ref, RecordRef PersonName, int Position, string Type, string Value) : BatchOperation(Ref)
{
    internal override IReadOnlyList<RecordRef> References => [PersonName];
}

public sealed record CreatePlaceOperation(string? Ref, string Name, RecordRef? ParentPlace) : BatchOperation(Ref)
{
    internal override IReadOnlyList<RecordRef> References => ParentPlace is { } parent ? [parent] : [];
}

public sealed record CreateFactOperation(string? Ref, string Type, string? Value, string? DateAsWritten, string? PlaceAsWritten, string? Date = null, RecordRef? Place = null, int Order = 0) : BatchOperation(Ref)
{
    internal override IReadOnlyList<RecordRef> References => Place is { } place ? [place] : [];
}

public sealed record CreateFactParticipantOperation(string? Ref, RecordRef Fact, RecordRef Person, string Role, string? RoleAsWritten, bool IsPrincipal) : BatchOperation(Ref)
{
    internal override IReadOnlyList<RecordRef> References => [Fact, Person];
}

public sealed record CreateRelationshipOperation(string? Ref, string Kind, RecordRef FromPerson, RecordRef ToPerson, string RelationshipType, string? Status, int Order = 0) : BatchOperation(Ref)
{
    internal override IReadOnlyList<RecordRef> References => [FromPerson, ToPerson];
}

public sealed record CreateIdentityLinkOperation(string? Ref, RecordRef RecordPerson, RecordRef Person, string Confidence, string? Reasoning) : BatchOperation(Ref)
{
    internal override IReadOnlyList<RecordRef> References => [RecordPerson, Person];
}

public sealed record CreateSupportLinkOperation(string? Ref, RecordRef Claim, string TargetType, RecordRef Target, string Stance, string? Note) : BatchOperation(Ref)
{
    internal override IReadOnlyList<RecordRef> References => [Claim, Target];
}

public sealed record CreateExternalIdOperation(string? Ref, string RecordType, RecordRef Record, string System, string Value) : BatchOperation(Ref)
{
    internal override IReadOnlyList<RecordRef> References => [Record];
}

public sealed record CreateMediaOperation(string? Ref, RecordRef Citation, string ContentType, long ByteSize, string Sha256, string? Caption) : BatchOperation(Ref)
{
    internal override IReadOnlyList<RecordRef> References => [Citation];
}

public readonly record struct RecordRef(Guid? Id, string? Ref);
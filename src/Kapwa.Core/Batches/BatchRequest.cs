using System.Text.Json.Serialization;

namespace Kapwa.Core.Batches;

public sealed record BatchRequest(IReadOnlyList<BatchOperation> Operations, string? IdempotencyKey = null, string? Fingerprint = null);

[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(CreateRepositoryOperation), "repository.create")]
[JsonDerivedType(typeof(UpdateRepositoryOperation), "repository.update")]
[JsonDerivedType(typeof(CreateHoldingOperation), "holding.create")]
[JsonDerivedType(typeof(UpdateHoldingOperation), "holding.update")]
[JsonDerivedType(typeof(CreateCitationHoldingOperation), "citation_holding.create")]
[JsonDerivedType(typeof(UpdateCitationHoldingOperation), "citation_holding.update")]
[JsonDerivedType(typeof(CreateSourceOperation), "source.create")]
[JsonDerivedType(typeof(CreateCitationOperation), "citation.create")]
[JsonDerivedType(typeof(UpdateSourceOperation), "source.update")]
[JsonDerivedType(typeof(UpdateCitationOperation), "citation.update")]
[JsonDerivedType(typeof(CreateCitationNameOperation), "citation_name.create")]
[JsonDerivedType(typeof(UpdateCitationNameOperation), "citation_name.update")]
[JsonDerivedType(typeof(LinkCitationNameOperation), "citation_name.link")]
[JsonDerivedType(typeof(CreateCitationLinkOperation), "citation_link.create")]
[JsonDerivedType(typeof(UpdateFactOperation), "fact.update")]
[JsonDerivedType(typeof(UpdateFactOrderOperation), "fact.order")]
[JsonDerivedType(typeof(UpdateRelationshipOperation), "relationship.update")]
[JsonDerivedType(typeof(CreatePersonOperation), "person.create")]
[JsonDerivedType(typeof(UpdatePersonOperation), "person.update")]
[JsonDerivedType(typeof(CreatePersonNameOperation), "person_name.create")]
[JsonDerivedType(typeof(UpdatePersonNameOperation), "person_name.update")]
[JsonDerivedType(typeof(CreateNamePartOperation), "name_part.create")]
[JsonDerivedType(typeof(CreatePlaceOperation), "place.create")]
[JsonDerivedType(typeof(UpdatePlaceOperation), "place.update")]
[JsonDerivedType(typeof(CreatePlaceNameOperation), "place_name.create")]
[JsonDerivedType(typeof(UpdatePlaceNameOperation), "place_name.update")]
[JsonDerivedType(typeof(MoveFactPlaceOperation), "fact.move_place")]
[JsonDerivedType(typeof(MovePlaceOperation), "place.move")]
[JsonDerivedType(typeof(MovePlaceNameOperation), "place_name.move")]
[JsonDerivedType(typeof(MergePlaceOperation), "place.merge")]
[JsonDerivedType(typeof(CreateFactOperation), "fact.create")]
[JsonDerivedType(typeof(CreateFactParticipantOperation), "fact_participant.create")]
[JsonDerivedType(typeof(CreateRelationshipOperation), "relationship.create")]
[JsonDerivedType(typeof(CreateExternalIdOperation), "external_id.create")]
[JsonDerivedType(typeof(CreateMediaOperation), "media.create")]
[JsonDerivedType(typeof(CreateHoldingMediaOperation), "media.create_on_holding")]
[JsonDerivedType(typeof(UpdateMediaOperation), "media.update")]
[JsonDerivedType(typeof(DeleteRecordOperation), "record.delete")]
[JsonDerivedType(typeof(UnlinkCitationNameOperation), "citation_name.unlink")]
public abstract record BatchOperation(string? Ref)
{
    // The records this operation points at. The executor validates every one before any write.
    internal virtual IReadOnlyList<RecordRef> References => [];
}

public sealed record CreateRepositoryOperation(string? Ref, string Name, string? Notes = null, string? Url = null) : BatchOperation(Ref);

public sealed record UpdateRepositoryOperation(string? Ref, RecordRef Repository, string Name, string? Notes = null, string? Url = null) : BatchOperation(Ref)
{
    internal override IReadOnlyList<RecordRef> References => [Repository];
}

public sealed record CreateHoldingOperation(string? Ref, RecordRef Source, RecordRef Repository, string? Note = null, string? Url = null) : BatchOperation(Ref)
{
    internal override IReadOnlyList<RecordRef> References => [Source, Repository];
}

public sealed record UpdateHoldingOperation(string? Ref, RecordRef Holding, string? Note, string? Url = null) : BatchOperation(Ref)
{
    internal override IReadOnlyList<RecordRef> References => [Holding];
}

public sealed record CreateCitationHoldingOperation(string? Ref, RecordRef Citation, RecordRef Holding, string? Locator, string? Url) : BatchOperation(Ref)
{
    internal override IReadOnlyList<RecordRef> References => [Citation, Holding];
}

public sealed record UpdateCitationHoldingOperation(string? Ref, RecordRef CitationHolding, string? Locator, string? Url) : BatchOperation(Ref)
{
    internal override IReadOnlyList<RecordRef> References => [CitationHolding];
}

public sealed record CreateSourceOperation(string? Ref, string Title, string? Notes = null, string? DateAsWritten = null, string? Date = null) : BatchOperation(Ref);

public sealed record CreateCitationOperation(string? Ref, RecordRef Source, string? Locator = null, string? Notes = null, string? Date = null) : BatchOperation(Ref)
{
    internal override IReadOnlyList<RecordRef> References => [Source];
}

public sealed record CreateCitationNameOperation(string? Ref, RecordRef Citation, int Position, string? NameAsWritten, string? Notes, RecordRef? Person = null) : BatchOperation(Ref)
{
    internal override IReadOnlyList<RecordRef> References => [Citation, .. Person is { } person ? [person] : Array.Empty<RecordRef>()];
}

public sealed record UpdateFactOrderOperation(string? Ref, RecordRef Fact, int Order) : BatchOperation(Ref)
{
    internal override IReadOnlyList<RecordRef> References => [Fact];
}

public sealed record UpdateCitationNameOperation(string? Ref, RecordRef CitationName, string? NameAsWritten, string? Notes) : BatchOperation(Ref)
{
    internal override IReadOnlyList<RecordRef> References => [CitationName];
}

public sealed record LinkCitationNameOperation(string? Ref, RecordRef CitationName, RecordRef Person) : BatchOperation(Ref)
{
    internal override IReadOnlyList<RecordRef> References => [CitationName, Person];
}

public sealed record CreateCitationLinkOperation(string? Ref, RecordRef Citation, int Position, RecordRef? Fact, RecordRef? Relationship, bool CreatedTarget) : BatchOperation(Ref)
{
    internal override IReadOnlyList<RecordRef> References => [Citation, .. Fact is { } fact ? [fact] : Array.Empty<RecordRef>(), .. Relationship is { } relationship ? [relationship] : Array.Empty<RecordRef>()];
}

public sealed record UpdateFactOperation(string? Ref, RecordRef Fact, string? Value, string? Date = null, RecordRef? Place = null, string? Notes = null) : BatchOperation(Ref)
{
    internal override IReadOnlyList<RecordRef> References => [Fact, .. Place is { } place ? [place] : Array.Empty<RecordRef>()];
}

public sealed record UpdateRelationshipOperation(string? Ref, RecordRef Relationship, string RelationshipType, string? Status, string? Notes = null) : BatchOperation(Ref)
{
    internal override IReadOnlyList<RecordRef> References => [Relationship];
}

public sealed record UpdateSourceOperation(string? Ref, RecordRef Source, string Title, string? Notes = null, string? DateAsWritten = null, string? Date = null) : BatchOperation(Ref)
{
    internal override IReadOnlyList<RecordRef> References => [Source];
}

public sealed record UpdateCitationOperation(string? Ref, RecordRef Citation, string? Locator = null, string? Notes = null, string? Date = null) : BatchOperation(Ref)
{
    internal override IReadOnlyList<RecordRef> References => [Citation];
}

public sealed record CreatePersonOperation(string? Ref, string Sex, string LivingStatus) : BatchOperation(Ref);

public sealed record UpdatePersonOperation(string? Ref, RecordRef Person, string Sex, string LivingStatus, Guid? PortraitMediaId = null) : BatchOperation(Ref)
{
    internal override IReadOnlyList<RecordRef> References => [Person];
}

public sealed record CreatePersonNameOperation(string? Ref, RecordRef Person, string NameAsWritten, int Order, string? SortKey = null) : BatchOperation(Ref)
{
    internal override IReadOnlyList<RecordRef> References => [Person];
}

public sealed record UpdatePersonNameOperation(string? Ref, RecordRef PersonName, string NameAsWritten, int Order, string? SortKey = null) : BatchOperation(Ref)
{
    internal override IReadOnlyList<RecordRef> References => [PersonName];
}

public sealed record CreateNamePartOperation(string? Ref, RecordRef PersonName, int Position, string Type, string Value) : BatchOperation(Ref)
{
    internal override IReadOnlyList<RecordRef> References => [PersonName];
}

public sealed record CreatePlaceOperation(string? Ref, string Name, RecordRef? ParentPlace) : BatchOperation(Ref)
{
    internal override IReadOnlyList<RecordRef> References => ParentPlace is { } parent ? [parent] : [];
}

public sealed record UpdatePlaceOperation(string? Ref, RecordRef Place, string Name, RecordRef? ParentPlace) : BatchOperation(Ref)
{
    internal override IReadOnlyList<RecordRef> References => ParentPlace is { } parent ? [Place, parent] : [Place];
}

public sealed record CreatePlaceNameOperation(string? Ref, RecordRef Place, string Name, int Order) : BatchOperation(Ref)
{
    internal override IReadOnlyList<RecordRef> References => [Place];
}

public sealed record UpdatePlaceNameOperation(string? Ref, RecordRef PlaceName, string Name, int Order) : BatchOperation(Ref)
{
    internal override IReadOnlyList<RecordRef> References => [PlaceName];
}

public sealed record MoveFactPlaceOperation(string? Ref, RecordRef Fact, RecordRef Place) : BatchOperation(Ref)
{
    internal override IReadOnlyList<RecordRef> References => [Fact, Place];
}

public sealed record MovePlaceOperation(string? Ref, RecordRef Place, RecordRef ParentPlace) : BatchOperation(Ref)
{
    internal override IReadOnlyList<RecordRef> References => [Place, ParentPlace];
}

public sealed record MovePlaceNameOperation(string? Ref, RecordRef PlaceName, RecordRef Place, int Order) : BatchOperation(Ref)
{
    internal override IReadOnlyList<RecordRef> References => [PlaceName, Place];
}

public sealed record MergePlaceOperation(string? Ref, RecordRef Place, RecordRef Into) : BatchOperation(Ref)
{
    internal override IReadOnlyList<RecordRef> References => [Place, Into];
}

public sealed record CreateFactOperation(string? Ref, string Type, string? Value, string? Date = null, RecordRef? Place = null, int Order = 0, string? Notes = null) : BatchOperation(Ref)
{
    internal override IReadOnlyList<RecordRef> References => Place is { } place ? [place] : [];
}

public sealed record CreateFactParticipantOperation(string? Ref, RecordRef Fact, RecordRef Person, string Role, string? RoleAsWritten) : BatchOperation(Ref)
{
    internal override IReadOnlyList<RecordRef> References => [Fact, Person];
}

public sealed record CreateRelationshipOperation(string? Ref, RecordRef FromPerson, RecordRef ToPerson, string RelationshipType, string? Status, int Order = 0, string? Notes = null) : BatchOperation(Ref)
{
    internal override IReadOnlyList<RecordRef> References => [FromPerson, ToPerson];
}

public sealed record CreateExternalIdOperation(string? Ref, string RecordType, RecordRef Record, string System, string Value) : BatchOperation(Ref)
{
    internal override IReadOnlyList<RecordRef> References => [Record];
}

public sealed record CreateMediaOperation(string? Ref, RecordRef CitationHolding, string ContentType, long ByteSize, string Sha256, string? Caption, string? FileName = null) : BatchOperation(Ref)
{
    internal override IReadOnlyList<RecordRef> References => [CitationHolding];
}

public sealed record CreateHoldingMediaOperation(string? Ref, RecordRef Holding, string ContentType, long ByteSize, string Sha256, string? FileName, string? Caption) : BatchOperation(Ref)
{
    internal override IReadOnlyList<RecordRef> References => [Holding];
}

// Changes what a stored image or file says about itself; its bytes, name and owner stay as they are.
public sealed record UpdateMediaOperation(string? Ref, RecordRef Media, string? Caption) : BatchOperation(Ref)
{
    internal override IReadOnlyList<RecordRef> References => [Media];
}

public readonly record struct RecordRef(Guid? Id, string? Ref);

public sealed record DeleteRecordOperation(string? Ref, string RecordType, RecordRef Record) : BatchOperation(Ref)
{
    internal override IReadOnlyList<RecordRef> References => [Record];
}

public sealed record UnlinkCitationNameOperation(string? Ref, RecordRef CitationName) : BatchOperation(Ref)
{
    internal override IReadOnlyList<RecordRef> References => [CitationName];
}
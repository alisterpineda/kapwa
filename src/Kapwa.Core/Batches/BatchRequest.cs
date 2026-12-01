using System.Text.Json.Serialization;

namespace Kapwa.Core.Batches;

public sealed record BatchRequest(Guid? TreeId, IReadOnlyList<BatchOperation> Operations, string? IdempotencyKey = null);

[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(CreateTreeOperation), "tree.create")]
[JsonDerivedType(typeof(RenameTreeOperation), "tree.rename")]
[JsonDerivedType(typeof(CreateSourceOperation), "source.create")]
[JsonDerivedType(typeof(CreateCitationOperation), "citation.create")]
[JsonDerivedType(typeof(CreateRecordPersonOperation), "record_person.create")]
[JsonDerivedType(typeof(CreateClaimOperation), "claim.create")]
[JsonDerivedType(typeof(CreateClaimParticipantOperation), "claim_participant.create")]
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

public sealed record CreateSourceOperation(string? Ref, string Title, string? TemplateKey, string? Fields) : BatchOperation(Ref);

public sealed record CreateCitationOperation(string? Ref, RecordRef Source, string? Book, string? Folio, string? FolioSide, string? EntryNumber, string? Film, string? ImageNumber, string? Url, DateOnly? AccessDate, string? TemplateKey, string? Fields) : BatchOperation(Ref)
{
    internal override IReadOnlyList<RecordRef> References => [Source];
}

public sealed record CreateRecordPersonOperation(string? Ref, RecordRef Citation, int Position, string? NameAsWritten) : BatchOperation(Ref)
{
    internal override IReadOnlyList<RecordRef> References => [Citation];
}

public sealed record CreateClaimOperation(string? Ref, RecordRef Citation, int Position, string Type, string? Value, string? DateAsWritten, string? PlaceAsWritten, string? Informant, string Quality) : BatchOperation(Ref)
{
    internal override IReadOnlyList<RecordRef> References => [Citation];
}

public sealed record CreateClaimParticipantOperation(string? Ref, RecordRef Claim, RecordRef RecordPerson, string Role, string? RoleAsWritten, bool IsPrincipal) : BatchOperation(Ref)
{
    internal override IReadOnlyList<RecordRef> References => [Claim, RecordPerson];
}

public readonly record struct RecordRef(Guid? Id, string? Ref);
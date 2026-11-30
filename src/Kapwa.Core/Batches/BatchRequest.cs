using System.Text.Json.Serialization;

namespace Kapwa.Core.Batches;

public sealed record BatchRequest(Guid? TreeId, IReadOnlyList<BatchOperation> Operations, string? IdempotencyKey = null);

[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(CreateTreeOperation), "tree.create")]
[JsonDerivedType(typeof(RenameTreeOperation), "tree.rename")]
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

public readonly record struct RecordRef(Guid? Id, string? Ref);
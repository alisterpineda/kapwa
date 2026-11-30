namespace Kapwa.Core.Batches;

public sealed record BatchResult(Guid BatchId, Guid TreeId, IReadOnlyList<OperationResult> Results);

public sealed record OperationResult(string? Ref, string RecordType, Guid RecordId, int Version);
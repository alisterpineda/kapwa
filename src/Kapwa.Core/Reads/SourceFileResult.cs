namespace Kapwa.Core.Reads;

public sealed record SourceFileResult(Guid? BatchId, Guid MediaId, Guid SourceId, string ContentType, long ByteSize, string Sha256, bool Created);

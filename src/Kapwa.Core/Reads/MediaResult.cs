namespace Kapwa.Core.Reads;

public sealed record MediaResult(Guid? BatchId, Guid MediaId, Guid? CitationId, string ContentType, long ByteSize, string Sha256, bool Created);
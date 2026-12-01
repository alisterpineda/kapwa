namespace Kapwa.Core.Reads;

public sealed record LinkRecordPersonsResult(Guid? BatchId, IReadOnlyList<Guid> LinkIds);
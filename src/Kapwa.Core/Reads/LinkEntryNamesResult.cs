namespace Kapwa.Core.Reads;

public sealed record LinkEntryNamesResult(Guid? BatchId, IReadOnlyList<Guid> EntryNameIds);